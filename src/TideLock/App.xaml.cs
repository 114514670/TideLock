using System;
using System.Windows;

namespace TideLock
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += (s, ev) =>
            {
                MessageBox.Show(ev.Exception.Message, "TideLock", MessageBoxButton.OK, MessageBoxImage.Error);
                ev.Handled = true;
            };

            // 命令行: --guard <exePath> → 解锁看门模式
            string[] args = e.Args;
            if (args.Length >= 2 && args[0] == "--guard")
            {
                var gw = new GuardWindow(args[1]);
                gw.Show();
                return;
            }

            // 单实例
            bool createdNew;
            using var mutex = new System.Threading.Mutex(true, "TideLock_Single", out createdNew);
            GC.KeepAlive(mutex);
            if (!createdNew)
            {
                MessageBox.Show("TideLock 已在运行。", "TideLock", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            // 主密码流程
            if (!LockStore.Exists)
            {
                var w = new FirstRunWindow();
                if (w.ShowDialog() == true)
                    new MainWindow(w.MasterPassword).Show();
                else Shutdown();
            }
            else
            {
                var w = new UnlockStoreWindow();
                if (w.ShowDialog() == true)
                    new MainWindow(w.MasterPassword).Show();
                else Shutdown();
            }
        }
    }
}
