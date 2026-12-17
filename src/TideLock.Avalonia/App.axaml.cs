using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace TideLock
{
    public partial class App : Application
    {
        public static bool TrayMode = false;
        public static bool Unlocked = false;
        public static string MasterPassword;
        public static MainWindow MainWin;
        public static int RunningGuards;          // 正处于"解锁运行中"的应用数（退出前提示）
        public static IClassicDesktopStyleApplicationLifetime Lifetime;
        public static bool Exiting;               // 真正退出中：MainWindow.OnClosing 据此跳过"驻留后台"逻辑

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            InstallGlobalErrorHandlers();
            // 主题：优先读取用户在设置页保存的偏好（跟随系统 / Light / Dark），
            // 其次兼容历史环境变量 TIDELOCK_THEME 强制覆盖（测试/临时用途）。
            ApplySavedTheme();
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            {
                Lifetime = d;
                d.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var args = d.Args ?? Array.Empty<string>();

                // Windows：guard 转发宿主 + 托盘（仅常驻/主程序进程；--guard 临时进程不建，避免托盘重复与转发错乱）
                bool isGuard = args.Length >= 2 && args[0] == "--guard";
                bool isTest = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TIDELOCK_TEST"));
                if (OperatingSystem.IsWindows() && !isGuard && !isTest) Native.InitHostAndTray(this);

                if (isGuard)
                {
                    var gw = new GuardWindow(args[1]);
                    if (gw.Invalid) { MsgDialog.Show("找不到封印文件（.tidevault），无法解锁：\n" + args[1] + "\n请用 TideLock 主程序检查该应用。"); }
                    else { gw.Show(); gw.Activate(); d.MainWindow = gw; }
                    base.OnFrameworkInitializationCompleted();
                    return;
                }

                TrayMode = args.Length >= 1 && args[0] == "/tray";
                if (TrayMode) { base.OnFrameworkInitializationCompleted(); return; }

                // 测试钩子：TIDELOCK_TEST=<first|unlock|main|settings|about|guard|password|manage|msg|busy>
                var test = Environment.GetEnvironmentVariable("TIDELOCK_TEST");
                if (!string.IsNullOrEmpty(test)) { Dispatcher.UIThread.Post(() => RunTest(test)); base.OnFrameworkInitializationCompleted(); return; }

                Dispatcher.UIThread.Post(RunMasterFlow);
            }
            base.OnFrameworkInitializationCompleted();
        }


        public void RunMasterFlow()
        {
            if (!LockStore.Exists)
            {
                var w = new FirstRunWindow();
                w.Closed += (_, _) =>
                {
                    if (w.Success) OpenMain(w.MasterPassword);
                    else if (!TrayMode && MainWin == null) ShutdownApp();
                };
                w.Show();
            }
            else
            {
                var w = new UnlockStoreWindow();
                w.Closed += (_, _) =>
                {
                    if (w.Success) OpenMain(w.MasterPassword);
                    else if (!TrayMode && MainWin == null) ShutdownApp();
                };
                w.Show();
            }
        }

        // ================= 主题偏好（跟随系统 / Light / Dark） =================
        public const string ThemeSystem = "System", ThemeLight = "Light", ThemeDark = "Dark";
        static string ThemeFile => Path.Combine(LockStore.DataDir, "theme.txt");

        public static string GetSavedTheme()
        {
            try
            {
                if (File.Exists(ThemeFile))
                {
                    var t = File.ReadAllText(ThemeFile).Trim();
                    if (t == ThemeLight || t == ThemeDark) return t;
                }
            }
            catch { }
            return ThemeSystem;
        }

        public static void ApplySavedTheme()
        {
            var app = Current as App;
            if (app == null) return;
            var env = Environment.GetEnvironmentVariable("TIDELOCK_THEME");   // 环境变量优先（测试用）
            var theme = (env == ThemeLight || env == ThemeDark) ? env : GetSavedTheme();
            app.RequestedThemeVariant = theme switch
            {
                ThemeLight => Avalonia.Styling.ThemeVariant.Light,
                ThemeDark => Avalonia.Styling.ThemeVariant.Dark,
                _ => Avalonia.Styling.ThemeVariant.Default
            };
        }

        public static void SetTheme(string theme)
        {
            if (theme != ThemeLight && theme != ThemeDark && theme != ThemeSystem) return;
            try
            {
                Directory.CreateDirectory(LockStore.DataDir);
                File.WriteAllText(ThemeFile, theme);
            }
            catch { }
            ApplySavedTheme();
        }

        // ================= 全局异常兜底 + 崩溃日志 =================
        // 日志：%LocalAppData%\TideLock\error.log（远程排查靠它）
        public static void LogError(string source, Exception ex)
        {
            try
            {
                Directory.CreateDirectory(LockStore.DataDir);
                File.AppendAllText(Path.Combine(LockStore.DataDir, "error.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{source}] v{Version}\n{ex}\n\n");
            }
            catch { }
        }
        public const string Version = "4.2.1";

        void InstallGlobalErrorHandlers()
        {
            Dispatcher.UIThread.UnhandledException += (s, ev) =>
            {
                LogError("UI", ev.Exception);
                ev.Handled = true;   // 不闪退：记录并提示，程序继续运行
                RecoverUi();
                try { MsgDialog.Show(ev.Exception.Message + "\n\n详细信息已记录到 error.log", "TideLock 出了点问题", error: true); }
                catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += (s, ev) =>
                LogError("AppDomain", ev.ExceptionObject as Exception ?? new Exception(ev.ExceptionObject?.ToString()));
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, ev) =>
            { LogError("Task", ev.Exception); ev.SetObserved(); };
        }

        /// <summary>异常兜底：把可能被意外禁用的窗口重新启用，避免界面"卡死"</summary>
        public static void RecoverUi()
        {
            try
            {
                var d = Lifetime;
                if (d == null) return;
                foreach (var w in d.Windows)
                {
                    try { if (!w.IsEnabled) w.IsEnabled = true; } catch { }
                }
            }
            catch { }
        }

        public void OpenMain(string masterPw)
        {
            MasterPassword = masterPw;
            Unlocked = true;
            if (MainWin == null) MainWin = new MainWindow(masterPw);
            MainWin.Show();
            MainWin.Activate();
            TamperGuard.Start(this, MainWin.Db, masterPw);   // 封印/看门篡改检测（4 秒一轮）
        }

        public void ShowMainOrUnlock()
        {
            if (Unlocked && MainWin != null) { MainWin.Show(); MainWin.Activate(); }
            else RunMasterFlow();
        }

        public async void ShutdownApp()
        {
            if (RunningGuards > 0)
            {
                bool? ok = await MsgDialog.AskAsync(
                    $"有 {RunningGuards} 个应用正处于解锁运行中。\n现在退出的话，它们退出后将不会自动重新上锁（下次打开 TideLock 时会自动恢复保护）。\n\n确定要退出吗？",
                    "退出 TideLock", App.ActiveWindow, "仍要退出");
                if (ok != true) return;
            }
            TamperGuard.Stop();
            Native.RemoveTrayAndHost();
            Exiting = true;                        // 放行窗口关闭，避免 OnClosing 又把它最小化回托盘
            Lifetime?.Shutdown();
        }

        /// <summary>取当前可作 Owner 的窗口</summary>
        public static Window ActiveWindow
        {
            get
            {
                var d = Lifetime;
                if (d == null) return null;
                return d.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible)
                       ?? d.MainWindow ?? d.Windows.OfType<Window>().FirstOrDefault();
            }
        }
    }
}
