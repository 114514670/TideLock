// ============================================================
//  Native —— Win32 互操作（仅 Windows 生效；其他平台全部空操作）
//  托盘驻留 / guard 转发宿主 / 开机自启
// ============================================================
using System;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace TideLock
{
    internal static class Native
    {
        public static bool IsWin => OperatingSystem.IsWindows();

        // ---------------- 托盘 ----------------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public class NOTIFYICONDATA
        {
            public IntPtr hWnd; public uint uID; public uint uFlags; public uint uCallbackMessage; public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState; public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
        }

        public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
        public const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10;
        public const int WM_TRAYICON = 0x8000 + 1;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern bool Shell_NotifyIconW(uint dwMessage, NOTIFYICONDATA lpData);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern uint ExtractIconExW(string szFileName, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowW([MarshalAs(UnmanagedType.LPWStr)] string className, string windowName);

        // ---------------- 隐藏消息窗口 ----------------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASSW
        {
            public uint style; public IntPtr lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
            public IntPtr hInstance; public IntPtr hIcon; public IntPtr hCursor; public IntPtr hbrBackground;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszMenuName;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        public delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern ushort RegisterClassW(ref WNDCLASSW lpWndClass);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateWindowExW(uint dwExStyle, [MarshalAs(UnmanagedType.LPWStr)] string lpClassName,
            [MarshalAs(UnmanagedType.LPWStr)] string lpWindowName, uint dwStyle, int x, int y, int w, int h,
            IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string moduleName);

        public const int WM_COPYDATA = 0x004A, WM_DESTROY = 0x0002;
        public const string GuardHostClass = "TideLockGuardHostWnd";

        // ---------------- 自启（纯 Win32 注册表，跨编译无依赖）----------------
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegOpenKeyExW(IntPtr hKey, [MarshalAs(UnmanagedType.LPWStr)] string sub, int opt, int sam, out IntPtr result);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegCreateKeyExW(IntPtr hKey, [MarshalAs(UnmanagedType.LPWStr)] string sub, int opt, IntPtr cls, int flags, int sam, IntPtr sa, out IntPtr result, out IntPtr disp);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegQueryValueExW(IntPtr hKey, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr res, out int type, IntPtr data, ref int size);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegSetValueExW(IntPtr hKey, [MarshalAs(UnmanagedType.LPWStr)] string name, int res, int type, byte[] data, int size);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegDeleteValueW(IntPtr hKey, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [DllImport("advapi32.dll")] static extern int RegCloseKey(IntPtr hKey);

        static readonly IntPtr HKCU = new IntPtr(unchecked((int)0x80000001));
        const int KEY_READ = 0x20001, KEY_WRITE = 0x20006, REG_SZ = 1;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "TideLock";

        public static bool GetAutoStart()
        {
            if (!IsWin) return false;
            if (RegOpenKeyExW(HKCU, RunKey, 0, KEY_READ, out var k) != 0) return false;
            int size = 0;
            int rc = RegQueryValueExW(k, RunName, IntPtr.Zero, out _, IntPtr.Zero, ref size);
            RegCloseKey(k);
            return rc == 0;
        }

        public static void SetAutoStart(bool enable)
        {
            if (!IsWin) return;
            if (RegCreateKeyExW(HKCU, RunKey, 0, IntPtr.Zero, 0, KEY_WRITE, IntPtr.Zero, out var k, out _) != 0)
                throw new InvalidOperationException("无法写入自启动注册表");
            try
            {
                if (enable)
                {
                    var cmd = $"\"{Environment.ProcessPath}\" /tray\0";
                    var bytes = System.Text.Encoding.Unicode.GetBytes(cmd);
                    int rc = RegSetValueExW(k, RunName, 0, REG_SZ, bytes, bytes.Length);
                    if (rc != 0) throw new InvalidOperationException("注册表写入失败（错误 " + rc + "）");
                }
                else
                {
                    int rc = RegDeleteValueW(k, RunName);
                    if (rc != 0 && rc != 2) throw new InvalidOperationException("注册表删除失败（错误 " + rc + "）");   // 2 = 本来就不存在
                }
            }
            finally { RegCloseKey(k); }
        }

        // ---------------- 宿主 + 托盘生命周期 ----------------
        static App _app;
        static IntPtr _hostHwnd;
        static WndProcDelegate _hostProc;
        static NOTIFYICONDATA _nid;
        static bool _trayOn;

        static IntPtr _trayIcon;   // 托盘图标句柄，退出时销毁

        public static void InitHostAndTray(App app)
        {
            if (!IsWin) return;
            _app = app;
            try
            {
                _hostProc = HostWndProc;
                var wc = new WNDCLASSW
                {
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_hostProc),
                    hInstance = GetModuleHandleW(null),
                    lpszClassName = GuardHostClass
                };
                RegisterClassW(ref wc);
                _hostHwnd = CreateWindowExW(0, GuardHostClass, "", 0x80000000, 0, 0, 0, 0,
                    IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);

                _trayIcon = GetSelfIcon();
                _nid = new NOTIFYICONDATA
                {
                    hWnd = _hostHwnd, uID = 1,
                    uFlags = NIF_MESSAGE | NIF_TIP,
                    uCallbackMessage = (uint)WM_TRAYICON,
                    hIcon = _trayIcon,
                    szTip = "TideLock · 左键打开 · 右键退出"
                };
                if (_nid.hIcon != IntPtr.Zero) _nid.uFlags |= NIF_ICON;
                _trayOn = Shell_NotifyIconW(NIM_ADD, _nid);
            }
            catch { }
        }

        public static void RemoveTrayAndHost()
        {
            if (!IsWin) return;
            try
            {
                if (_trayOn) Shell_NotifyIconW(NIM_DELETE, _nid);
                if (_hostHwnd != IntPtr.Zero) DestroyWindow(_hostHwnd);
                if (_trayIcon != IntPtr.Zero) { DestroyIcon(_trayIcon); _trayIcon = IntPtr.Zero; }
            }
            catch { }
            _trayOn = false; _hostHwnd = IntPtr.Zero;
        }

        public static void TrayTip(string title, string text)
        {
            if (!IsWin || !_trayOn) return;
            try
            {
                _nid.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_INFO;
                _nid.szInfoTitle = title;
                _nid.szInfo = text;
                Shell_NotifyIconW(NIM_MODIFY, _nid);
            }
            catch { }
        }

        static IntPtr GetSelfIcon()
        {
            try
            {
                var large = new IntPtr[1]; var small = new IntPtr[1];
                if (ExtractIconExW(Environment.ProcessPath ?? "", 0, large, small, 1) > 0)
                {
                    var picked = small[0] != IntPtr.Zero ? small[0] : large[0];
                    var unused = small[0] != IntPtr.Zero ? large[0] : small[0];
                    if (unused != IntPtr.Zero) DestroyIcon(unused);   // 另一个句柄不能泄漏
                    return picked;
                }
            }
            catch { }
            return IntPtr.Zero;
        }

        static IntPtr HostWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_TRAYICON)
            {
                int evt = (int)(lParam.ToInt64() & 0xFFFF);
                if (evt == 0x0202 || evt == 0x0203)
                    Dispatcher.UIThread.Post(() => _app.ShowMainOrUnlock());
                else if (evt == 0x0205)
                    Dispatcher.UIThread.Post(() => _app.ShutdownApp());
                return IntPtr.Zero;
            }
            if (msg == WM_COPYDATA)
            {
                var cds = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
                if (cds.cbData > 2 && cds.dwData == (IntPtr)1)
                {
                    var path = Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2)?.TrimEnd('\0');
                    if (!string.IsNullOrEmpty(path))
                        Dispatcher.UIThread.Post(() =>
                        {
                            var gw = new GuardWindow(path);
                            if (gw.Invalid) MsgDialog.Show("找不到封印文件（.tidevault），无法解锁：\n" + path);
                            else { gw.Show(); gw.Activate(); }
                        });
                }
                return (IntPtr)1;
            }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }
}
