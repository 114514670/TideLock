// ============================================================
//  Native —— Win32 互操作（托盘驻留 / guard 转发 / 开机自启）
// ============================================================
using System;
using System.Runtime.InteropServices;

namespace TideLock
{
    internal static class Native
    {
        public const int SW_MINIMIZE = 6;
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        // ---------------- 托盘图标 ----------------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public class NOTIFYICONDATA
        {
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags;
        }

        public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
        public const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10;
        public const int WM_TRAYICON = 0x8000 + 1;      // WM_APP+1 托盘回调

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern bool Shell_NotifyIconW(uint dwMessage, NOTIFYICONDATA lpData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern uint ExtractIconExW(string szFileName, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);

        /// <summary>提取自身 exe 的小图标句柄（给托盘用）</summary>
        public static IntPtr GetSelfSmallIcon()
        {
            try
            {
                var large = new IntPtr[1]; var small = new IntPtr[1];
                if (ExtractIconExW(Environment.ProcessPath ?? "", 0, large, small, 1) > 0 && small[0] != IntPtr.Zero)
                    return small[0];
            }
            catch { }
            return IntPtr.Zero;
        }

        // ---------------- 隐藏消息窗口（guard 转发宿主）----------------
        [StructLayout(LayoutKind.Sequential)]
        public struct WNDCLASSW
        {
            public uint style; public IntPtr lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
            public IntPtr hInstance; public IntPtr hIcon; public IntPtr hCursor; public IntPtr hbrBackground;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszMenuName;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        public const int WM_COPYDATA = 0x004A;
        public const int WM_USER_SHOWTRAY = 0x0400 + 0x101;   // stub→宿主：显示主界面
        public const int WM_DESTROY = 0x0002;

        public delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern ushort RegisterClassW(ref WNDCLASSW lpWndClass);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWindowExW(uint dwExStyle, [MarshalAs(UnmanagedType.LPWStr)] string lpClassName,
            [MarshalAs(UnmanagedType.LPWStr)] string lpWindowName, uint dwStyle, int x, int y, int w, int h,
            IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

        [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandleW(string moduleName);

        /// <summary>guard 转发宿主窗口类名（stub 用 FindWindowW 找它）</summary>
        public const string GuardHostClass = "TideLockGuardHostWnd";

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowW([MarshalAs(UnmanagedType.LPWStr)] string className, string windowName);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint msg, IntPtr wParam, ref COPYDATASTRUCT lParam,
            uint fuFlags, uint uTimeout, out IntPtr result);

        // ---------------- 开机自启（HKCU Run 键）----------------
        public const string RunKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        public const string RunValueName = "TideLock";

        public static bool GetAutoStart()
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
                return k?.GetValue(RunValueName) != null;
            }
            catch { return false; }
        }

        public static void SetAutoStart(bool enable)
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enable)
                k.SetValue(RunValueName, $"\"{Environment.ProcessPath}\" /tray");
            else
                k.DeleteValue(RunValueName, false);
        }
    }
}
