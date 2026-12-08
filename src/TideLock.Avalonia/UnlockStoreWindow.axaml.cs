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

        public UnlockStoreWindow() { InitializeComponent(); }

        async void OnEnter(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { e.Handled = true; await VerifyAsync(); }
        }

        async void OnOk(object s, RoutedEventArgs e) => await VerifyAsync();

        async Task VerifyAsync()
        {
            var pw = Pw.Text ?? "";
            if (pw.Length == 0) { Pw.Focus(); return; }
            IsEnabled = false;
            LockDb db = null;
            try { db = await Task.Run(() => LockStore.Open(pw)); }
            catch (InvalidOperationException ex)
            {
                IsEnabled = true;
                Err.Text = ex.Message + "\n请把数据目录里的 error.log 和 store.tide 发给开发者。";
                App.LogError("UnlockStore", ex);
                Err.IsVisible = true;
                return;
            }
            IsEnabled = true;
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
