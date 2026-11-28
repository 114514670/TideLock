using System.Windows;

namespace TideLock
{
    public partial class ChangeMasterDialog : Window
    {
        readonly MainWindow _main;
        public ChangeMasterDialog(MainWindow main) { InitializeComponent(); _main = main; }

        void OnOk(object s, RoutedEventArgs e)
        {
            // 验证旧密码
            if (LockStore.Open(PwOld.Password) == null)
            { MessageBox.Show("当前主密码不正确。", "提示"); PwOld.Focus(); return; }

            var p1 = Pw1.Password;
            if (string.IsNullOrEmpty(p1) || p1.Length < 4)
            { MessageBox.Show("新密码至少 4 位。", "提示"); Pw1.Focus(); return; }
            if (p1 != Pw2.Password)
            { MessageBox.Show("两次输入不一致。", "提示"); Pw2.Focus(); return; }

            // 重新封印库 + 主密码生效
            var newPw = p1;
            var busy = new BusyWindow("正在重新封印锁定数据库…");
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var db = _main.Db;
                    LockStore.Initialize(newPw, db, db.Hint);
                    Dispatcher.Invoke(() => { busy.Close(); MessageBox.Show("主密码已修改。", "TideLock"); DialogResult = true; });
                }
                catch (System.Exception ex)
                {
                    Dispatcher.Invoke(() => { busy.Close(); MessageBox.Show("失败：" + ex.Message, "TideLock"); });
                }
            });
            busy.Owner = Window.GetWindow(this);
            busy.ShowDialog();
        }
    }
}
