using System;
using System.Linq;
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
