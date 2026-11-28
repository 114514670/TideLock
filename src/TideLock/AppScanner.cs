// ============================================================
//  AppScanner —— 枚举本机应用（开始菜单/桌面快捷方式/常见目录）
//  Win7~11 兼容：IShellLink COM + ExtractIconEx 图标提取
// ============================================================
using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TideLock
{
    public class AppItem
    {
        public string ExePath;
        public string Name;
        public string SourceDir;
        public ImageSource Icon;
    }

    public static class AppScanner
    {
        // ---------- .lnk 解析（COM，Win7 兼容）----------
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLinkObject { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214EE-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out ushort pwHotkey);
            void SetHotkey(ushort wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPath, int dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        public static string ResolveLnk(string lnkPath)
        {
            try
            {
                var link = (IShellLinkW)new ShellLinkObject();
                ((IPersistFile)link).Load(lnkPath, 0x00000014);   // STGM_READ
                var sb = new System.Text.StringBuilder(1024);
                link.GetPath(sb, 1024, IntPtr.Zero, 0);   // SLGP_UNCPATH? 0=raw path
                var p = sb.ToString();
                return string.IsNullOrWhiteSpace(p) ? null : p;
            }
            catch { return null; }
        }

        // ---------- 图标 ----------
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern uint ExtractIconExW(string szFileName, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfoW(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbSizeFileInfo, uint uFlags);

        const uint SHGFI_ICON = 0x100, SHGFI_LARGEICON = 0x0, SHGFI_USEFILEATTRIBUTES = 0x10;
        const uint FILE_ATTRIBUTE_NORMAL = 0x80;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint dwAttributes; }

        public static ImageSource GetIcon(string exePath, int size = 48)
        {
            IntPtr hIcon = IntPtr.Zero;
            try
            {
                if (File.Exists(exePath))
                {
                    var large = new IntPtr[1]; var small = new IntPtr[1];
                    if (ExtractIconExW(exePath, 0, large, small, 1) > 0 && large[0] != IntPtr.Zero)
                        hIcon = large[0];
                }
                if (hIcon == IntPtr.Zero)
                {
                    var fi = new SHFILEINFO();
                    hIcon = SHGetFileInfoW(exePath, FILE_ATTRIBUTE_NORMAL, ref fi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON | (File.Exists(exePath) ? 0 : SHGFI_USEFILEATTRIBUTES));
                }
                if (hIcon == IntPtr.Zero) return null;

                var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            catch { return null; }
            finally
            {
                if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
            }
        }

        // ---------- 扫描 ----------
        public static List<AppItem> Scan(Action<int, int> progress = null)
        {
            var seen = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);
            var dirs = new List<string>();

            // 开始菜单（用户+公共）+ 桌面（用户+公共）
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            // 常见安装位置（浅层枚举）
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) + "\\Microsoft\\Windows\\Start Menu\\Programs");

            int done = 0, total = dirs.Count;
            foreach (var d in dirs)
            {
                done++;
                progress?.Invoke(done, total);
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (var f in Directory.EnumerateFiles(d, "*.lnk", SearchOption.AllDirectories))
                    {
                        var target = ResolveLnk(f);
                        if (string.IsNullOrEmpty(target)) continue;
                        target = target.Trim('"');
                        if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!File.Exists(target)) continue;
                        if (seen.ContainsKey(target)) continue;
                        seen[target] = new AppItem
                        {
                            ExePath = target,
                            Name = Path.GetFileNameWithoutExtension(target),
                            SourceDir = d
                        };
                    }
                }
                catch { }
            }

            // 直接 exe（Program Files 浅层 + LocalAppData 常见厂商目录，避免全盘慢扫）
            foreach (var d in new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            })
            {
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(d))
                    {
                        try
                        {
                            foreach (var f in Directory.EnumerateFiles(sub, "*.exe", SearchOption.TopDirectoryOnly))
                            {
                                if (seen.ContainsKey(f)) continue;
                                if (f.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // 卸载器跳过
                                seen[f] = new AppItem { ExePath = f, Name = Path.GetFileNameWithoutExtension(f), SourceDir = sub };
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            var list = new List<AppItem>(seen.Values);
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        static void AddDir(List<string> dirs, string d)
        {
            if (!string.IsNullOrEmpty(d) && !dirs.Any(x => x.Equals(d, StringComparison.OrdinalIgnoreCase))) dirs.Add(d);
        }
    }
}
