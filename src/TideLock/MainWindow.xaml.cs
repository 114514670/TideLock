using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace TideLock
{
    public partial class MainWindow : Window
    {
        internal readonly string MasterPassword;
        internal LockDb Db;
        internal AppsPage _appsPage;

        public MainWindow(string masterPassword)
        {
            InitializeComponent();
            MasterPassword = masterPassword;
            Db = LockStore.Open(masterPassword) ?? new LockDb();
            _appsPage = new AppsPage(this);
            OnNavApps(null, null);
        }

        internal void SaveDb() => LockStore.Save(MasterPassword, Db);

        void OnMin(object s, RoutedEventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.ShowWindow(hwnd, Native.SW_MINIMIZE);
        }
        // ✕ = 驻留后台（托盘继续守卫；右键托盘退出）
        static bool _hideTipShown = false;
        void OnClose(object s, RoutedEventArgs e)
        {
            Hide();
            if (!_hideTipShown)
            {
                _hideTipShown = true;
                (App.Current as App)?.TrayTip("TideLock", "已驻留后台：左键托盘打开，右键退出。解锁弹窗保持秒出。");
            }
        }

        void OnNavApps(object s, RoutedEventArgs e) => ContentHost.Content = _appsPage;
        void OnNavSettings(object s, RoutedEventArgs e) => ContentHost.Content = new SettingsPage(this);
        void OnNavAbout(object s, RoutedEventArgs e) => ContentHost.Content = new AboutPage();
    }
}
