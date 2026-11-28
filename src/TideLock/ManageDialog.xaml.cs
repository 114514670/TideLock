using System;
using System.IO;
using System.Security.Cryptography;
using System.Windows;

namespace TideLock
{
    public partial class ManageDialog : Window
    {
        public enum Act { None, Run, Remove, ChangePw }
        public Act Action = Act.None;
        public string Password;

        readonly string _path, _vault;

        public ManageDialog(string name, string path)
        {
            InitializeComponent();
            AppName.Text = name;
            _path = path;
            _vault = path + TideVault.VaultExt;
            PathText.Text = path;
        }

        bool CheckPw()
        {
            if (string.IsNullOrEmpty(Pw.Password))
            { Pw.Focus(); return false; }

            // 密码验证走完整潮汐流程（600k 派生 + GCM tag）
            try
            {
                var ok = TideVault.TryVerify(TideCore.LockKeys(Pw.Password), File.ReadAllBytes(_vault));
                if (!ok)
                {
                    Err.Visibility = Visibility.Visible;
                    Pw.SelectAll();
                    return false;
                }
                Password = Pw.Password;
                return true;
            }
            catch (Exception e)
            {
                MessageBox.Show("验证失败：" + e.Message, "TideLock");
                return false;
            }
        }

        void OnRun(object s, RoutedEventArgs e) { if (CheckPw()) { Action = Act.Run; DialogResult = true; } }
        void OnChange(object s, RoutedEventArgs e) { if (CheckPw()) { Action = Act.ChangePw; DialogResult = true; } }
        void OnRemove(object s, RoutedEventArgs e)
        {
            if (!CheckPw()) return;
            if (MessageBox.Show("确定要完全移除对该应用的保护吗？\n（需要先验证密码，之后该 EXE 恢复原样）",
                    "确认", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            { Action = Act.Remove; DialogResult = true; }
        }
    }
}
