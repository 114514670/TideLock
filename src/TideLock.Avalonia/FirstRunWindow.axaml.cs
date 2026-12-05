using Avalonia.Controls;
using Avalonia.Interactivity;

namespace TideLock
{
    public partial class FirstRunWindow : Window
    {
        public string MasterPassword;
        public bool Success;

        public FirstRunWindow() { InitializeComponent(); }

        void OnPwChanged(object s, Avalonia.Controls.TextChangedEventArgs e) => StrengthL.Text = PwStrength.Assess(Pw1.Text);

        void OnOk(object s, RoutedEventArgs e)
        {
            var p1 = Pw1.Text ?? "";
            if (p1.Length < 4) { MsgDialog.Show("主密码至少 4 位。"); Pw1.Focus(); return; }
            if (p1 != (Pw2.Text ?? "")) { MsgDialog.Show("两次输入不一致。"); Pw2.Focus(); return; }

            try
            {
                LockStore.Initialize(p1, new LockDb(), HintBox.Text ?? "");
            }
            catch (System.Exception ex)
            {
                MsgDialog.Show("初始化失败：" + ex.Message, error: true);
                return;
            }
            MasterPassword = p1;
            Success = true;
            Close();
        }
    }
}
