using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace TideLock
{
    public partial class PasswordDialog : Window
    {
        public enum Mode { SetLock, ChangePw, Verify }
        readonly Mode _mode;
        public string Password1, Hint;
        public bool HintTouched;
        public bool Ok;

        public PasswordDialog(string itemName, Mode mode, string message = null)
        {
            InitializeComponent();
            _mode = mode;
            PasswordReveal.Attach(Pw1); PasswordReveal.Attach(Pw2);

            if (mode == Mode.Verify)
            {
                // 篡改确认：只输一个密码，不要强度提示/二次输入/提示填写
                Title = "确认修改";
                TitleText.Text = $"确认「{itemName}」的修改";
                SubText.Text = message ?? "请输入该应用的应用密码以确认。";
                Pw1.Watermark = "应用密码";
                Pw2.IsVisible = false;
                StrengthL.IsVisible = false;
                HintBox.IsVisible = false;
                WarnBox.IsVisible = false;
                OkBtn.Content = "确认";
                return;
            }

            Title = mode == Mode.SetLock ? "设置应用密码" : "更换应用密码";
            TitleText.Text = mode == Mode.SetLock ? $"为「{itemName}」设置密码" : "设置新的应用密码";
            SubText.Text = "此密码只保护这一个应用，与主密码相互独立。";
            if (mode == Mode.SetLock) HintBox.IsVisible = true;
            else { HintBox.IsVisible = true; HintBox.Watermark = "新提示（可选；留空则清除旧提示）"; HintBox.TextChanged += (_, _) => HintTouched = true; WarnBox.IsVisible = false; }

            Opened += (_, _) => Pw1.Focus();
        }

        void OnPwChanged(object s, TextChangedEventArgs e) => StrengthL.Text = PwStrength.Assess(Pw1.Text);

        void OnDrag(object s, PointerPressedEventArgs e)
        {
            if (DialogHost.InsideButton(e.Source)) return;
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Ok = false; Close(); }
            else if (e.Key == Key.Enter) { e.Handled = true; OnOk(s, new RoutedEventArgs()); }
        }

        void OnCancel(object s, RoutedEventArgs e) { if (!IsVisible) return; Ok = false; Close(); }

        void OnOk(object s, RoutedEventArgs e)
        {
            if (!IsVisible) return;      // 回车与默认按钮可能各触发一次，避免重复关闭
            var p1 = Pw1.Text ?? "";
            if (_mode == Mode.Verify)
            {
                if (p1.Length < 1) { Pw1.Focus(); return; }
                Password1 = p1;
                Ok = true;
                Close();
                return;
            }
            if (p1.Length < 4) { MsgDialog.Show("密码至少 4 位。", owner: this); Pw1.Focus(); return; }
            if (p1 != (Pw2.Text ?? "")) { MsgDialog.Show("两次输入不一致。", owner: this); Pw2.Focus(); return; }
            Password1 = p1;
            Hint = HintBox.Text;
            Ok = true;
            Close();
        }
    }
}
