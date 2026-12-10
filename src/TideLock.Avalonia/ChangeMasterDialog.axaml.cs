using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace TideLock
{
    public partial class ChangeMasterDialog : Window
    {
        readonly MainWindow _main;
        public ChangeMasterDialog(MainWindow main) { InitializeComponent(); _main = main; }

        void OnCancel(object s, RoutedEventArgs e) => Close(false);

        async void OnOk(object s, RoutedEventArgs e)
        {
            var old = PwOld.Text ?? "";
            var p1 = Pw1.Text ?? "";
            if (p1.Length < 4) { MsgDialog.Show("新密码至少 4 位。", owner: this); Pw1.Focus(); return; }
            if (p1 != (Pw2.Text ?? "")) { MsgDialog.Show("两次输入不一致。", owner: this); Pw2.Focus(); return; }

            var busy = BusyWindow.Show("正在重新封印锁定数据库…", this);
            IsEnabled = false;
            var result = await Task.Run(() =>
            {
                try
                {
                    if (LockStore.Open(old) == null) return "当前主密码不正确。";
                    var db = _main.Db;
                    LockStore.Initialize(p1, db, db.Hint);
                    return null;
                }
                catch (Exception ex) { return "失败：" + ex.Message; }
            });
            busy.Close();
            IsEnabled = true;
            if (result != null) { MsgDialog.Show(result, owner: this); return; }

            App.MasterPassword = p1;
            _main.MasterPassword = p1;      // 主窗口同步，否则后续保存会用旧密码重新封印
            MsgDialog.Show("主密码已修改。", owner: this);
            Close(true);
        }
    }
}
