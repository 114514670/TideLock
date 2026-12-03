using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace TideLock
{
    public partial class ManageDialog : Window
    {
        public enum Act { None, Run, Remove, ChangePw }
        public Act Action = Act.None;
        public string Password;
        readonly string _vault;

        public ManageDialog(string name, string path)
        {
            InitializeComponent();
            AppName.Text = name;
            _vault = path + TideVault.VaultExt;
            PathText.Text = path;
        }

        async Task<bool> CheckPwAsync()
        {
            var pw = Pw.Text ?? "";
            if (pw.Length == 0) { Pw.Focus(); return false; }
            IsEnabled = false;
            var ok = await Task.Run(() => TideVault.TryVerify(TideCore.LockKeys(pw), File.ReadAllBytes(_vault)));
            IsEnabled = true;
            if (!ok)
            {
                Err.IsVisible = true;
                Pw.SelectAll(); Pw.Focus();
                return false;
            }
            Password = pw;
            return true;
        }

        async void OnEnter(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { e.Handled = true; if (await CheckPwAsync()) { Action = Act.Run; Close(true); } }
        }

        async void OnRun(object s, RoutedEventArgs e) { if (await CheckPwAsync()) { Action = Act.Run; Close(true); } }
        async void OnChange(object s, RoutedEventArgs e) { if (await CheckPwAsync()) { Action = Act.ChangePw; Close(true); } }
        void OnCancel(object s, RoutedEventArgs e) => Close(false);

        async void OnRemove(object s, RoutedEventArgs e)
        {
            if (!await CheckPwAsync()) return;
            var confirm = new MsgDialog();
            confirm.TitleText.Text = "移除保护";
            confirm.BodyText.Text = "确定要完全移除对该应用的保护吗？\n该 EXE 将恢复为原始文件，不再需要密码。";
            confirm.CancelBtn.IsVisible = true;
            if (await confirm.ShowDialog<bool?>(this) == true) { Action = Act.Remove; Close(true); }
        }
    }
}
