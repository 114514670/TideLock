using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;

namespace TideLock
{
    public partial class MainWindow : Window
    {
        internal readonly string MasterPassword;
        internal LockDb Db;
        internal AppsPage _appsPage;
        static bool _hideTipShown = false;

        public MainWindow(string masterPassword)
        {
            InitializeComponent();
            MasterPassword = masterPassword;
            Db = LockStore.Open(masterPassword) ?? new LockDb();
            _appsPage = new AppsPage(this);
            Nav.SelectedIndex = 0;
        }

        internal void SaveDb() => LockStore.Save(MasterPassword, Db);

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            // ✕ = 驻留后台（托盘左键打开 / 右键退出）
            if (!App.TrayMode || IsVisible)
            {
                e.Cancel = true;
                Hide();
                if (!_hideTipShown)
                {
                    _hideTipShown = true;
                    Native.TrayTip("TideLock", "已驻留后台：左键托盘打开，右键退出。解锁弹窗保持秒出。");
                }
                if (!Native.IsWin) (Application.Current as App)?.ShutdownApp();   // 非 Windows 无托盘，直接退出
            }
            base.OnClosing(e);
        }

        void OnNav(object s, SelectionChangedEventArgs e)
        {
            if (ContentHost == null) return;
            switch (Nav.SelectedIndex)
            {
                case 0: ContentHost.Content = _appsPage; break;
                case 1: ContentHost.Content = new SettingsPage(this); break;
                case 2: ContentHost.Content = new AboutPage(); break;
            }
        }
    }
}
