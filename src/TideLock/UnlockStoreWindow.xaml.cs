using System.Windows;
using System.Windows.Input;

namespace TideLock
{
    public partial class UnlockStoreWindow : Window
    {
        public string MasterPassword;

        public UnlockStoreWindow() { InitializeComponent(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { try { DragMove(); } catch { } }

        void OnEnter(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) OnOk(null, null); }

        void OnOk(object s, RoutedEventArgs e)
        {
            var db = LockStore.Open(Pw.Password);
            if (db == null)
            {
                Err.Visibility = System.Windows.Visibility.Visible;
                Pw.SelectAll();
                return;
            }
            MasterPassword = Pw.Password;
            DialogResult = true;
        }
    }
}
