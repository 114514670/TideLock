using System.Windows;

namespace TideLock
{
    public partial class PasswordDialog : Window
    {
        public enum Mode { SetLock, ChangePw }

        readonly Mode _mode;
        public string Password1, Hint;

        public PasswordDialog(string itemName, Mode mode)
        {
            InitializeComponent();
            _mode = mode;
            Title = mode == Mode.SetLock ? "设置应用密码" : "更换应用密码";
            TitleText.Text = mode == Mode.SetLock
                ? $"为「{itemName}」设置密码"
                : "设置新的应用密码";
            SubText.Text = "此密码只保护这一个应用，与主密码相互独立。";
            if (mode == Mode.SetLock)
            {
                HintLabel.Visibility = Visibility.Visible;
                HintBox.Visibility = Visibility.Visible;
            }
        }

        void OnOk(object s, RoutedEventArgs e)
        {
            var p1 = Pw1.Password;
            if (string.IsNullOrEmpty(p1) || p1.Length < 4)
            { MessageBox.Show("密码至少 4 位。", "提示"); Pw1.Focus(); return; }
            if (p1 != Pw2.Password)
            { MessageBox.Show("两次输入不一致。", "提示"); Pw2.Focus(); return; }

            Password1 = p1;
            Hint = _mode == Mode.SetLock ? HintBox.Text : null;
            DialogResult = true;
        }
    }
}
