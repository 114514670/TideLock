using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TideLock
{
    public partial class FirstRunWindow : Window
    {
        public string MasterPassword;

        public FirstRunWindow() { InitializeComponent(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { try { DragMove(); } catch { } }

        void OnOk(object s, RoutedEventArgs e)
        {
            var p1 = Pw1.Password;
            if (string.IsNullOrEmpty(p1) || p1.Length < 4)
            { Pw1.Focus(); MessageBox.Show("密码至少 4 位。", "提示"); return; }
            if (p1 != Pw2.Password)
            { Pw2.Focus(); MessageBox.Show("两次输入不一致。", "提示"); return; }

            MasterPassword = p1;
            LockStore.Initialize(p1, new LockDb(), HintBox.Text);
            DialogResult = true;
        }
    }
}
