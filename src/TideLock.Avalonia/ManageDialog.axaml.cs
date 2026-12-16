using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace TideLock
{
    public partial class ManageDialog : Window
    {
        public enum Act { None, Run, Remove, ChangePw }
        public Act Action = Act.None;
        public string Password;
        readonly string _vault;

        public bool IsFile;      // 非 EXE 文件（文案不同）

        public ManageDialog(string name, string path)
        {
            InitializeComponent();
            PasswordReveal.Attach(Pw);
            AppName.Text = name;
            _vault = path + TideVault.VaultExt;
            PathText.Text = path;
            IsFile = !LockEngine.IsExeKind(path);
            Opened += (_, _) => Pw.Focus();
        }

        /// <summary>所有操作（除 ✕）都先验证密码；失败给出明确提示，不让用户抓瞎</summary>
        async Task<bool> EnsurePwAsync()
        {
            if (!IsVisible) return false;
            Err.IsVisible = false;

            var pw = Pw.Text ?? "";
            if (pw.Length == 0)
            {
                Err.Text = "请先输入该应用的应用密码。";
                Err.IsVisible = true;
                Pw.Focus();
                return false;
            }

            var busy = BusyWindow.Show("正在校验密码…", this);
            bool ok = false;
            try { ok = await Task.Run(() => TideVault.TryVerifyFile(TideCore.LockKeys(pw), _vault)); }
            catch (Exception ex) { App.LogError("ManageVerify", ex); }
            finally { busy.Finish(); }

            if (!ok)
            {
                Err.Text = "密码不正确，请重新输入。";
                Err.IsVisible = true;
                Pw.SelectAll(); Pw.Focus();
                return false;
            }
            Password = pw;
            return true;
        }

        void OnDrag(object s, PointerPressedEventArgs e)
        {
            if (DialogHost.InsideButton(e.Source)) return;
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Action = Act.None; Close(); }
        }

        // 回车 = 解锁运行一次（不占按钮位）
        async void OnEnter(object s, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (await EnsurePwAsync()) { Action = Act.Run; Close(); }
        }

        async void OnChange(object s, RoutedEventArgs e)
        {
            if (await EnsurePwAsync()) { Action = Act.ChangePw; Close(); }
        }

        void OnCancel(object s, RoutedEventArgs e) { if (!IsVisible) return; Action = Act.None; Close(); }

        async void OnRemove(object s, RoutedEventArgs e)
        {
            if (!await EnsurePwAsync()) return;
            var confirm = new MsgDialog();
            confirm.TitleText.Text = "移除保护";
            confirm.BodyText.Text = $"确定要完全移除对「{AppName.Text}」的保护吗？\n该文件将恢复为原始内容，不再需要密码。";
            confirm.CancelBtn.IsVisible = true;
            if (await DialogHost.ShowAsync(confirm, this, () => confirm.Ok)) { Action = Act.Remove; Close(); }
        }
    }
}
