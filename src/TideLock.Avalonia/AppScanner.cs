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
        public Avalonia.Media.Imaging.Bitmap Icon;   // 内存缓存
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
            try
            {
                if (!File.Exists(exePath)) return null;
                var large = new IntPtr[1]; var small = new IntPtr[1];
                if (ExtractIconExW(exePath, 0, large, small, 1) > 0)
                    hIcon = large[0] != IntPtr.Zero ? large[0] : small[0];
                if (hIcon == IntPtr.Zero) return null;

                if (!GetIconInfo(hIcon, out var ii)) { DestroyIcon(hIcon); return null; }
                void FreeGdi()
                {
                    if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
                    if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                }
                int w = 0, h = 0;
                if (ii.hbmColor != IntPtr.Zero)
                {
                    var bm = new BITMAP();
                    if (GetObjectW(ii.hbmColor, Marshal.SizeOf<BITMAP>(), ref bm) == 0) { FreeGdi(); DestroyIcon(hIcon); return null; }
                    w = bm.bmWidth; h = bm.bmHeight;
                }
                if (w <= 0 || h <= 0 || w > 512 || h > 512) { FreeGdi(); DestroyIcon(hIcon); return null; }

                var bi = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = w, biHeight = -h,           // top-down
                    biPlanes = 1, biBitCount = 32, biCompression = 0
                };
                int stride = w * 4;
                var buf = Marshal.AllocHGlobal(stride * h);
                var hdc = CreateCompatibleDC(IntPtr.Zero);
                int got = GetDIBits(hdc, ii.hbmColor, 0, (uint)h, buf, ref bi, 0);
                DeleteDC(hdc);
                if (got == 0) { Marshal.FreeHGlobal(buf); FreeGdi(); DestroyIcon(hIcon); return null; }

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
                Marshal.FreeHGlobal(buf);
                FreeGdi();
                DestroyIcon(hIcon);
                return wb;
            }
            catch { return null; }
            finally { if (hIcon != IntPtr.Zero) DestroyIcon(hIcon); }
        }

        // ---------- 扫描 ----------
        public static List<AppItem> Scan(Action<int, int> progress = null)
        {
            var seen = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);
            if (!OperatingSystem.IsWindows()) return new List<AppItem>(seen.Values);
            var dirs = new List<string>();
            void AddDir(string d) { if (!string.IsNullOrEmpty(d) && !dirs.Contains(d)) dirs.Add(d); }

            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));

            int done = 0, total = Math.Max(1, dirs.Count);
            foreach (var d in dirs)
            {
                progress?.Invoke(++done, total);
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (var f in Directory.EnumerateFiles(d, "*.lnk", SearchOption.AllDirectories))
                    {
                        var target = ResolveLnk(f);
                        if (string.IsNullOrEmpty(target)) continue;
                        target = target.Trim('"');
                        if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!File.Exists(target) || seen.ContainsKey(target)) continue;
                        seen[target] = new AppItem { ExePath = target, Name = Path.GetFileNameWithoutExtension(target), SourceDir = d };
                    }
                }
                catch { }
            }

            foreach (var d in new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (var f in Directory.EnumerateFiles(d, "*.exe", SearchOption.TopDirectoryOnly))
                    {
                        if (seen.ContainsKey(f) || f.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        seen[f] = new AppItem { ExePath = f, Name = Path.GetFileNameWithoutExtension(f), SourceDir = d };
                    }
                    foreach (var sub in Directory.EnumerateDirectories(d))
                    {
                        try
                        {
                            foreach (var f in Directory.EnumerateFiles(sub, "*.exe", SearchOption.TopDirectoryOnly))
                            {
                                if (seen.ContainsKey(f)) continue;
                                if (f.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                seen[f] = new AppItem { ExePath = f, Name = Path.GetFileNameWithoutExtension(f), SourceDir = sub };
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            // 不列出 TideLock 自身目录下的文件
            var selfDir = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
            var list = seen.Values.Where(a => selfDir.Length == 0 ||
                    !a.ExePath.StartsWith(selfDir, StringComparison.OrdinalIgnoreCase)).ToList();
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }
    }
}
