using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace TideLock
{
    public partial class SettingsPage : UserControl
    {
        readonly MainWindow _main;
        bool _ready = false;

        public SettingsPage(MainWindow main)
        {
            InitializeComponent();
            _main = main;
            DbInfo.Text = $"当前保护 {_main.Db.Apps.Count} 个应用 · 潮汐 V4 全程加密 · 不存储任何密码";
            DataDirText.Text = LockStore.DataDir;
            AutoSwitch.IsChecked = Native.GetAutoStart();
            // 主题选择：按保存值定位 ComboBoxItem
            var savedTheme = App.GetSavedTheme();
            foreach (var item in ThemeCombo.Items.OfType<ComboBoxItem>())
                if ((string)item.Tag == savedTheme) { ThemeCombo.SelectedItem = item; break; }
            RefreshState();
            _ready = true;
            Loaded += (_, _) => Motion.Cascade(RootPanel);   // 每次进入"设置"：卡片自上而下展开
        }

        void RefreshState()
        {
            bool on = AutoSwitch.IsChecked == true;
            AutoState.Text = on ? "已启用 · 开机即驻后台" : "未启用";
            AutoState.Foreground = (Avalonia.Media.IBrush)Avalonia.Application.Current.FindResource(on ? "Brush.Success" : "Brush.OnSurfaceVariant");
        }

        async void OnSecurityAudit(object s, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.ActiveWindow;
            var busy = BusyWindow.Show("正在体检所有封印与看门程序…", owner);
            busy.SetDetail("校验封印指纹 · 看门程序 · 残留标记");
            SecurityAudit.Report report = null;
            Exception error = null;
            try { report = await Task.Run(() => SecurityAudit.Run(_main.Db)); }
            catch (Exception ex) { App.LogError("SecurityAudit", ex); error = ex; }
            finally { busy.Finish(); }

            if (error != null) { MsgDialog.Show("体检失败：" + error.Message, error: true, owner: owner); return; }
            var hasSevere = report.Findings.Any(f => f.Severe);
            MsgDialog.Show(SecurityAudit.Format(report), "安全体检报告", error: hasSevere, owner: owner);
        }

        void OnThemeChanged(object s, SelectionChangedEventArgs e)
        {
            if (!_ready) return;
            if (ThemeCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
                App.SetTheme(tag);
        }

        void OnAutoChanged(object s, RoutedEventArgs e)
        {
            if (!_ready) return;
            try { Native.SetAutoStart(AutoSwitch.IsChecked == true); }
            catch (Exception ex)
            {
                MsgDialog.Show("设置开机自启失败：" + ex.Message, error: true);
                _ready = false; AutoSwitch.IsChecked = false; _ready = true;
            }
            RefreshState();
        }

        void OnOpenDataDir(object s, RoutedEventArgs e)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(LockStore.DataDir) { UseShellExecute = true }); }
            catch (Exception ex) { MsgDialog.Show("无法打开目录：" + ex.Message); }
        }

        async void OnChangeMaster(object s, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.ActiveWindow;
            var dlg = new ChangeMasterDialog(_main);
            await DialogHost.ShowAsync(dlg, owner, () => dlg.Ok);
            DbInfo.Text = $"当前保护 {_main.Db.Apps.Count} 个应用 · 潮汐 V4 全程加密 · 不存储任何密码";
        }
    }
}

