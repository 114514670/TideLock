using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace TideLock
{
    public partial class App : Application
    {
        internal static bool TrayMode = false;          // /tray 启动：驻留不弹窗
        internal static bool Unlocked = false;          // 本次驻留内是否已解锁过
        internal static string MasterPassword;          // 解锁后的主密码（内存）
        internal static MainWindow MainWin;
        static IntPtr _hostHwnd;
        static Native.WndProcDelegate _hostProc;
        static Native.NOTIFYICONDATA _nid;
        static bool _trayOn = false;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;   // 驻留后台：仅托盘右键退出
            DispatcherUnhandledException += (s, ev) =>
            {
                MessageBox.Show(ev.Exception.Message, "TideLock", MessageBoxButton.OK, MessageBoxImage.Error);
                ev.Handled = true;
            };

            string[] args = e.Args;

            // ---- guard 模式（stub 拉起，且找不到驻留宿主时才走到这里）----
            if (args.Length >= 2 && args[0] == "--guard")
            {
                var gw = new GuardWindow(args[1]);
                gw.Show();
                return;
            }

            // ---- /tray 模式：开机驻留 ----
            TrayMode = args.Length >= 1 && args[0] == "/tray";

            // ---- guard 转发宿主 + 托盘（常驻，任何模式都注册）----
            CreateHostWindow();
            CreateTray(TrayMode ? "TideLock 后台守卫已就绪" : "TideLock 正在运行");

            if (TrayMode) return;                      // 不弹窗，静默驻留

            // ---- 常规启动：主密码流程 ----
            RunMasterFlow();
        }

        // ================= 主密码流程 =================
        void RunMasterFlow()
        {
            if (!LockStore.Exists)
            {
                var w = new FirstRunWindow();
                if (w.ShowDialog() == true) OpenMain(w.MasterPassword);
                else { ExitApp(); return; }
            }
            else
            {
                var w = new UnlockStoreWindow();
                if (w.ShowDialog() == true) OpenMain(w.MasterPassword);
                else { ExitApp(); return; }
            }
        }

        void OpenMain(string masterPw)
        {
            MasterPassword = masterPw;
            Unlocked = true;
            if (MainWin == null) MainWin = new MainWindow(masterPw);
            MainWin.Show();
            MainWin.Activate();
        }

        // ================= Win32 宿主窗口 =================
        void CreateHostWindow()
        {
            _hostProc = HostWndProc;   // 防 GC
            var wc = new Native.WNDCLASSW
            {
                style = 0,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_hostProc),
                hInstance = Native.GetModuleHandleW(null),
                lpszClassName = Native.GuardHostClass
            };
            Native.RegisterClassW(ref wc);
            _hostHwnd = Native.CreateWindowExW(0, Native.GuardHostClass, "", 0x80000000 /*WS_POPUP*/,
                0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
            // 注：POPUP 隐藏窗口可被 stub FindWindowW 找到
        }

        // ================= 托盘 =================
        void CreateTray(string tip)
        {
            _nid = new Native.NOTIFYICONDATA
            {
                hWnd = _hostHwnd,
                uID = 1,
                uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP,
                uCallbackMessage = (uint)Native.WM_TRAYICON,
                hIcon = Native.GetSelfSmallIcon(),
                szTip = tip + " · 左键打开 · 右键退出"
            };
            if (Native.GetSelfSmallIcon() == IntPtr.Zero) _nid.uFlags = Native.NIF_MESSAGE | Native.NIF_TIP;
            _trayOn = Native.Shell_NotifyIconW(Native.NIM_ADD, _nid);
        }

        void RemoveTray() { if (_trayOn) { Native.Shell_NotifyIconW(Native.NIM_DELETE, _nid); _trayOn = false; } }

        // ================= 宿主消息处理 =================
        IntPtr HostWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == Native.WM_TRAYICON)
            {
                int evt = lParam.ToInt32() & 0xFFFF;
                if (evt == 0x0202 /*左键抬起*/ || evt == 0x0203 /*左键双击*/)
                    Dispatcher.BeginInvoke(() => ShowMainOrUnlock());
                else if (evt == 0x0205 /*右键抬起*/)
                    Dispatcher.BeginInvoke(() => ExitApp());
                return IntPtr.Zero;
            }
            if (msg == Native.WM_COPYDATA)
            {
                // stub 转发的解锁请求：<exePath>
                var cds = Marshal.PtrToStructure<Native.COPYDATASTRUCT>(lParam);
                if (cds.cbData > 0 && cds.dwData == (IntPtr)1)
                {
                    var path = Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2);
                    Dispatcher.BeginInvoke(() =>
                    {
                        var gw = new GuardWindow(path);
                        gw.Show();
                        gw.Activate();
                    });
                }
                return (IntPtr)1;
            }
            if (msg == Native.WM_DESTROY) { RemoveTray(); return IntPtr.Zero; }
            return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        // ================= 驻留流程 =================
        void ShowMainOrUnlock()
        {
            if (Unlocked && MainWin != null) { MainWin.Show(); MainWin.Activate(); }
            else RunMasterFlow();
        }

        internal void ExitApp()
        {
            RemoveTray();
            if (_hostHwnd != IntPtr.Zero) Native.DestroyWindow(_hostHwnd);
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            RemoveTray();
            base.OnExit(e);
        }

        // 首次驻留气泡提示
        internal void TrayTip(string title, string text)
        {
            if (!_trayOn) return;
            _nid.uFlags = Native.NIF_INFO;
            _nid.szInfoTitle = title;
            _nid.szInfo = text;
            Native.Shell_NotifyIconW(Native.NIM_MODIFY, _nid);
        }
    }
}
