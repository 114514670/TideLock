using Avalonia.Controls;
using Avalonia.Interactivity;

namespace TideLock
{
    public partial class PasswordDialog : Window
    {
        public enum Mode { SetLock, ChangePw }
        readonly Mode _mode;
        public string Password1, Hint;
        public bool HintTouched;

        public PasswordDialog(string itemName, Mode mode)
        {
            InitializeComponent();
            _mode = mode;
            Title = mode == Mode.SetLock ? "设置应用密码" : "更换应用密码";
            TitleText.Text = mode == Mode.SetLock ? $"为「{itemName}」设置密码" : "设置新的应用密码";
            SubText.Text = "此密码只保护这一个应用，与主密码相互独立。";
            if (mode == Mode.SetLock) HintBox.IsVisible = true;
            else { HintBox.IsVisible = true; HintBox.Watermark = "新提示（可选；留空则清除旧提示）"; HintBox.TextChanged += (_, _) => HintTouched = true; WarnBox.IsVisible = false; }
        }

        void OnPwChanged(object s, Avalonia.Controls.TextChangedEventArgs e) => StrengthL.Text = PwStrength.Assess(Pw1.Text);

        void OnCancel(object s, RoutedEventArgs e) => Close(false);

        void OnOk(object s, RoutedEventArgs e)
        {
            var p1 = Pw1.Text ?? "";
            if (p1.Length < 4) { MsgDialog.Show("密码至少 4 位。", owner: this); Pw1.Focus(); return; }
            if (p1 != (Pw2.Text ?? "")) { MsgDialog.Show("两次输入不一致。", owner: this); Pw2.Focus(); return; }
            Password1 = p1;
            Hint = HintBox.Text;
            Close(true);
        }
    }
}
