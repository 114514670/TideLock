using System;
using System.Windows;
using System.Windows.Controls;

namespace TideLock
{
    public partial class SettingsPage : Page
    {
        readonly MainWindow _main;
        public SettingsPage(MainWindow main)
        {
            InitializeComponent();
            _main = main;
            DbInfo.Text = $"当前保护 {_main.Db.Apps.Count} 个应用 · 潮汐 V3 加密";
            DataDirText.Text = LockStore.DataDir;
            RefreshAutoState();
        }

        void RefreshAutoState()
        {
            bool on = Native.GetAutoStart();
            AutoState.Text = on ? "已启用 · 开机即驻后台" : "未启用";
            AutoBtn.Content = on ? "关闭" : "启用";
        }

        void OnToggleAuto(object s, RoutedEventArgs e)
        {
            try
            {
                bool on = Native.GetAutoStart();
                Native.SetAutoStart(!on);
                RefreshAutoState();
            }
            catch (Exception ex)
            {
                MessageBox.Show("设置开机自启失败：" + ex.Message, "TideLock");
            }
        }

        void OnChangeMaster(object s, RoutedEventArgs e)
        {
            var dlg = new ChangeMasterDialog(_main);
            if (dlg.ShowDialog() == true)
            {
                DbInfo.Text = $"当前保护 {_main.Db.Apps.Count} 个应用 · 潮汐 V3 加密";
            }
        }
    }
}
