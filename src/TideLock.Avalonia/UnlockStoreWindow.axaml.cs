using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace TideLock
{
    public partial class UnlockStoreWindow : Window
    {
        public string MasterPassword;
        public bool Success;

        public UnlockStoreWindow() { InitializeComponent(); PasswordReveal.Attach(Pw); Opened += (_, _) => Pw.Focus(); }

        async void OnEnter(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { e.Handled = true; await VerifyAsync(); }
        }

        async void OnOk(object s, RoutedEventArgs e) => await VerifyAsync();

        async Task VerifyAsync()
        {
            if (!IsVisible) return;
            var pw = Pw.Text ?? "";
            if (pw.Length == 0) { Pw.Focus(); return; }

            var busy = BusyWindow.Show("正在校验主密码…", this);
            busy.SetDetail("潮汐密钥派生 600,000 轮");
            LockDb db = null;
            string fatal = null;
            try { db = await Task.Run(() => LockStore.Open(pw)); }
            catch (Exception ex) { App.LogError("UnlockStore", ex); fatal = ex.Message; }
            finally { busy.Finish(); }

            if (fatal != null)
            {
                Err.Text = fatal + "\n请把数据目录里的 error.log 和 store.tide 发给开发者。";
                Err.IsVisible = true;
                return;
            }
            if (db == null)
            {
                Err.IsVisible = true;
                Pw.SelectAll();
                Pw.Focus();
                return;
            }
            MasterPassword = pw;
            Success = true;
            Close();
        }
    }
}
