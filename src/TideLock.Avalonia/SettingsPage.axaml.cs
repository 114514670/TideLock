using System;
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

