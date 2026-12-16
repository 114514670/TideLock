using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using System.Linq;
using Avalonia.Threading;

namespace TideLock
{
    public partial class MainWindow : Window
    {
        internal string MasterPassword;
        internal LockDb Db;
        internal AppsPage _appsPage;
        static bool _hideTipShown = false;

        public MainWindow(string masterPassword)
        {
            InitializeComponent();
            MdTitleBar.Attach(this, TitleBar, showMinMax: true);   // 自定义标题栏；失败自动回退
            MasterPassword = masterPassword;
            Db = LockStore.Open(masterPassword) ?? new LockDb();
            _appsPage = new AppsPage(this);
            Nav.SelectedIndex = 0;

            // 修复残留（上次运行期间被杀）：看门放回原位，保护优先
            var paths = Db.Apps.Select(a => a.ExePath).ToList();
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                int n = LockEngine.RepairPending(paths);
                if (n > 0) Dispatcher.UIThread.Post(() => MsgDialog.Show($"检测到 {n} 个应用上次未正常重新上锁，已自动恢复保护。"));
            });
        }

        internal void SaveDb() => LockStore.Save(MasterPassword, Db);

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            // 真正退出流程（托盘右键退出）已设 Exiting：直接放行，不再驻留后台
            if (App.Exiting) { base.OnClosing(e); return; }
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
            Control page = null;
            switch (Nav.SelectedIndex)
            {
                case 0: page = _appsPage; break;
                case 1: page = new SettingsPage(this); break;
                case 2: page = new AboutPage(); break;
            }
            if (page == null) return;
            ContentHost.Content = page;
            Motion.Enter(page, 0, fromY: 10, durationMs: 220);   // 页面切换：淡入 + 上滑
            // 切回"保护"页也重新播放列表逐行展开（页面实例复用，Loaded 不会再触发）
            if (page == _appsPage) Avalonia.Threading.Dispatcher.UIThread.Post(() => _appsPage.PlayEnter());
        }
    }
}
