using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace TideLock
{
    public partial class FirstRunWindow : Window
    {
        public string MasterPassword;
        public bool Success;

        public FirstRunWindow() { InitializeComponent(); PasswordReveal.Attach(Pw1); PasswordReveal.Attach(Pw2); Opened += (_, _) => Pw1.Focus(); }

        void OnPwChanged(object s, TextChangedEventArgs e) => StrengthL.Text = PwStrength.Assess(Pw1.Text);

        async void OnOk(object s, RoutedEventArgs e)
        {
            if (!IsVisible) return;
            var p1 = Pw1.Text ?? "";
            if (p1.Length < 4) { MsgDialog.Show("主密码至少 4 位。", owner: this); Pw1.Focus(); return; }
            if (p1 != (Pw2.Text ?? "")) { MsgDialog.Show("两次输入不一致。", owner: this); Pw2.Focus(); return; }

            var busy = BusyWindow.Show("正在创建锁定数据库…", this);
            busy.SetDetail("潮汐密钥派生 600,000 轮 · 正在生成加密数据库");
            string err = null;
            try
            {
                var hint = HintBox.Text ?? "";
                await Task.Run(() => LockStore.Initialize(p1, new LockDb(), hint));
            }
            catch (Exception ex) { App.LogError("FirstRun", ex); err = ex.Message; }
            finally { busy.Finish(); }

            if (err != null) { MsgDialog.Show("初始化失败：" + err, error: true, owner: this); return; }
            MasterPassword = p1;
            Success = true;
            Close();
        }
    }
}
