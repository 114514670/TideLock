// ============================================================
//  AppScanner —— 枚举本机应用 + 图标提取（Win32；非 Windows 返回空）
// ============================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace TideLock
{
    public class AppItem
    {
        public string ExePath;
        public string Name;
        public string SourceDir;
        public bool Missing;                          // 锁定记录还在，但文件已不存在
        public Avalonia.Media.Imaging.Bitmap Icon;    // 内存缓存
        internal int Priority;                        // 名称可信度（越大越优先）
    }

    public static class AppScanner
    {
        // ---- 图标持久化：已上锁应用原位是看门程序，需用上锁前保存的原图标 ----
        public static string SaveIcon(string exePath, string name)
        {
            try
            {
                var bmp = GetIcon(exePath, 48);
                if (bmp == null) return null;
                var dir = Path.Combine(LockStore.DataDir, "icons");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(exePath.ToLowerInvariant()))) + ".png");
                bmp.Save(file);
                return file;
            }
            catch { return null; }
        }
        public static Avalonia.Media.Imaging.Bitmap LoadIcon(string path)
        {
            try { return File.Exists(path) ? new Avalonia.Media.Imaging.Bitmap(path) : null; }
            catch { return null; }
        }
        public static void DeleteIcon(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLinkObject { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214EE-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl); void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out ushort pwHotkey); void SetHotkey(ushort wHotkey);
            void GetShowCmd(out int piShowCmd); void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPath, int dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        public static string ResolveLnk(string lnkPath)
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                var link = (IShellLinkW)new ShellLinkObject();
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(lnkPath, 0x00000014);
                var sb = new System.Text.StringBuilder(1024);
                link.GetPath(sb, 1024, IntPtr.Zero, 0);
                var p = sb.ToString();
                return string.IsNullOrWhiteSpace(p) ? null : p;
            }
            catch { return null; }
        }

        // ---------- 图标 → Avalonia Bitmap ----------
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern uint ExtractIconExW(string szFileName, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential)]
        struct ICONINFO { public bool fIcon; public int xHotspot; public int yHotspot; public IntPtr hbmMask; public IntPtr hbmColor; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public ushort biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }

        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
        [DllImport("gdi32.dll")] static extern int GetObjectW(IntPtr h, int c, ref BITMAP pv);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, IntPtr bits, ref BITMAPINFOHEADER bmi, uint usage);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr ho);

        public static Bitmap GetIcon(string exePath, int size = 48)
        {
            if (!OperatingSystem.IsWindows()) return null;
            IntPtr hIcon = IntPtr.Zero;
            IntPtr unusedIcon = IntPtr.Zero;
            IntPtr buf = IntPtr.Zero;
            bool gotInfo = false;
            ICONINFO ii = default;
            try
            {
                if (!File.Exists(exePath)) return null;
                var large = new IntPtr[1]; var small = new IntPtr[1];
                if (ExtractIconExW(exePath, 0, large, small, 1) > 0)
                {
                    hIcon = large[0] != IntPtr.Zero ? large[0] : small[0];
                    unusedIcon = large[0] != IntPtr.Zero ? small[0] : large[0];   // 另一个句柄不能泄漏
                }
                if (hIcon == IntPtr.Zero) return null;

                if (!GetIconInfo(hIcon, out ii)) return null;
                gotInfo = true;
                int w = 0, h = 0;
                if (ii.hbmColor != IntPtr.Zero)
                {
                    var bm = new BITMAP();
                    if (GetObjectW(ii.hbmColor, Marshal.SizeOf<BITMAP>(), ref bm) == 0) return null;
                    w = bm.bmWidth; h = bm.bmHeight;
                }
                if (w <= 0 || h <= 0 || w > 512 || h > 512) return null;

                var bi = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = w, biHeight = -h,           // top-down
                    biPlanes = 1, biBitCount = 32, biCompression = 0
                };
                int stride = w * 4;
                buf = Marshal.AllocHGlobal(stride * h);
                var hdc = CreateCompatibleDC(IntPtr.Zero);
                int got = GetDIBits(hdc, ii.hbmColor, 0, (uint)h, buf, ref bi, 0);
                DeleteDC(hdc);
                if (got == 0) return null;

                var wb = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                using (var l = wb.Lock())
                {
                    unsafe
                    {
                        for (int y = 0; y < h; y++)
                        {
                            var src = (byte*)buf + (long)y * stride;
                            var dst = (byte*)l.Address + y * l.RowBytes;
                            for (int x = 0; x < w; x++)
                            {
                                // BGRA → BGRA；对全透明老图标用 alpha=255 兜底
                                dst[0] = src[0]; dst[1] = src[1]; dst[2] = src[2];
                                dst[3] = src[3];
                                src += 4; dst += 4;
                            }
                        }
                    }
                }
                return wb;
            }
            catch { return null; }
            finally
            {
                // 所有 GDI 资源在此统一释放且各一次，杜绝双重销毁与句柄泄漏。
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                if (gotInfo)
                {
                    if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
                    if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                }
                if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
                if (unusedIcon != IntPtr.Zero) DestroyIcon(unusedIcon);
            }
        }

        // ---------- 扫描：直接读系统「已安装应用」 ----------
        //  来源：App Paths（注册表） + 卸载项（DisplaysName/DisplayIcon）
        //        + 开始菜单/桌面快捷方式 → 合并去重，名称取可信度最高者
        public static List<AppItem> Scan(Action<int, int> progress = null)
        {
            var seen = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);
            if (!OperatingSystem.IsWindows()) return new List<AppItem>(seen.Values);

            int step = 0;
            void Tick() { step++; progress?.Invoke(step, 5); }

            // ---------- 1) App Paths：EXE 的权威登记处 ----------
            const string AppPaths = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";
            foreach (var view in new[] { Reg.VIEW_64, Reg.VIEW_32 })
                foreach (var root in new[] { Reg.HKLM, Reg.HKCU })
                {
                    foreach (var sub in Reg.SubKeys(root, AppPaths, view))
                    {
                        var p = CleanExePath(Reg.GetString(root, AppPaths + "\\" + sub, "", view));
                        if (p != null) Add(seen, p, Path.GetFileNameWithoutExtension(sub), 2, "");
                    }
                }
            Tick();

            // ---------- 2) 卸载项：系统「应用和功能」列表的来源 ----------
            const string Uninst = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            foreach (var view in new[] { Reg.VIEW_64, Reg.VIEW_32 })
                foreach (var root in new[] { Reg.HKLM, Reg.HKCU })
                {
                    foreach (var sub in Reg.SubKeys(root, Uninst, view))
                    {
                        var key = Uninst + "\\" + sub;
                        try
                        {
                            if (Reg.GetDword(root, key, "SystemComponent", view) == 1) continue;
                            if (Reg.GetDword(root, key, "NoDisplay", view) == 1) continue;
                            var name = Reg.GetString(root, key, "DisplayName", view);
                            if (string.IsNullOrWhiteSpace(name)) continue;
                            var p = CleanExePath(Reg.GetString(root, key, "DisplayIcon", view));
                            if (p == null) p = GuessFromInstallLocation(root, key, view);
                            if (p != null) Add(seen, p, name.Trim(), 4, "");
                        }
                        catch { }
                    }
                }
            Tick();

            // ---------- 3) 开始菜单 / 桌面快捷方式（用户实际点的入口） ----------
            var dirs = new List<string>();
            void AddDir(string d) { if (!string.IsNullOrEmpty(d) && !dirs.Contains(d)) dirs.Add(d); }
            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));

            foreach (var d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (var f in Directory.EnumerateFiles(d, "*.lnk", SearchOption.AllDirectories))
                    {
                        var target = CleanExePath(ResolveLnk(f));
                        if (target == null) continue;
                        Add(seen, target, Path.GetFileNameWithoutExtension(f), 3, d);
                    }
                }
                catch { }
            }
            Tick();

            // ---------- 4) 过滤噪声 + 自身 ----------
            var selfDir = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
            var list = new List<AppItem>();
            foreach (var a in seen.Values)
            {
                if (selfDir.Length > 0 && a.ExePath.StartsWith(selfDir, StringComparison.OrdinalIgnoreCase)) continue;
                if (LooksNoise(a.ExePath)) continue;
                list.Add(a);
            }
            Tick();

            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        /// <summary>去掉引号/参数/图标序号，只保留存在的 .exe 路径</summary>
        static string CleanExePath(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim();
            if (s.StartsWith("\""))
            {
                int q = s.IndexOf('"', 1);
                if (q > 1) s = s.Substring(1, q - 1);
            }
            else
            {
                int comma = s.IndexOf(',');
                if (comma > 0 && s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) > 0) s = s.Substring(0, comma);
            }
            try { s = Environment.ExpandEnvironmentVariables(s); } catch { }
            int i = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            s = s.Substring(0, i + 4).Trim().Trim('"');
            if (s.Length < 5 || !Path.IsPathRooted(s)) return null;
            try { return File.Exists(s) ? Path.GetFullPath(s) : null; } catch { return null; }
        }

        static void Add(Dictionary<string, AppItem> map, string path, string name, int priority, string sourceDir)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
            if (map.TryGetValue(path, out var old))
            {
                if (priority > old.Priority) { old.Name = name; old.Priority = priority; }
                return;
            }
            map[path] = new AppItem { ExePath = path, Name = name.Trim(), SourceDir = sourceDir, Priority = priority };
        }

        /// <summary>卸载项没有 DisplayIcon 时，从 InstallLocation 里唯一的 EXE 推断</summary>
        static string GuessFromInstallLocation(IntPtr root, string key, int view)
        {
            try
            {
                var loc = Reg.GetString(root, key, "InstallLocation", view);
                if (string.IsNullOrWhiteSpace(loc)) return null;
                loc = Environment.ExpandEnvironmentVariables(loc).Trim().Trim('"');
                if (!Directory.Exists(loc)) return null;
                string only = null; int n = 0;
                foreach (var f in Directory.EnumerateFiles(loc, "*.exe", SearchOption.TopDirectoryOnly))
                {
                    if (LooksNoise(f)) continue;
                    only = f; n++;
                    if (n > 1) break;
                }
                return n == 1 ? only : null;
            }
            catch { return null; }
        }

        /// <summary>安装器 / 更新器 / 卸载器 / 系统组件等不应出现在应用列表里</summary>
        static bool LooksNoise(string path)
        {
            var f = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (f.Length == 0) return true;
            if (f.StartsWith("unins") || f.StartsWith("uninst") || f.StartsWith("uninstall")) return true;
            if (f.StartsWith("setup") || f.StartsWith("install") || f.StartsWith("update") || f.EndsWith("updater")) return true;
            if (f.StartsWith("crash") || f.Contains("crashpad") || f.Contains("report")) return true;
            if (f.StartsWith("vcredist") || f.Contains("vc_redist") || f.StartsWith("dotnet")) return true;
            if (f == "msiexec" || f == "cmd" || f == "powershell" || f == "wscript" || f == "cscript") return true;

            foreach (var bad in new[]
            {
                @"\Windows\", @"\WindowsApps\", @"\Common Files\", @"\Windows\System32",
                @"\ProgramData\Microsoft\", @"\Microsoft\EdgeUpdate\", @"\Google\Update\",
                @"\Package Cache\", @"\$Recycle.Bin\", @"\Temp\", @"\SoftwareDistribution\"
            })
                if (path.IndexOf(bad, StringComparison.OrdinalIgnoreCase) >= 0) return true;

            return false;
        }
    }
}
