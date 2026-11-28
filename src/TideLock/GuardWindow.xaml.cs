using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace TideLock
{
    public partial class GuardWindow : Window
    {
        readonly string _exePath;

        public GuardWindow(string exePath)
        {
            InitializeComponent();
            _exePath = exePath;

            var vault = exePath + TideVault.VaultExt;
            if (!File.Exists(vault))
            {
                MessageBox.Show("封印文件缺失：\n" + vault, "TideLock 看门", MessageBoxButton.OK, MessageBoxImage.Warning);
                Close();
                return;
            }

            AppName.Text = Path.GetFileNameWithoutExtension(exePath);
            Title = "解锁 · " + AppName.Text;
            var icon = AppScanner.GetIcon(exePath, 48);   // stub 的图标
            if (icon != null) AppIcon.Source = icon;
            else AppIcon.Visibility = Visibility.Collapsed;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { try { DragMove(); } catch { } }
        void OnEnter(object s, KeyEventArgs e) { if (e.Key == Key.Enter) OnOk(null, null); }

        void OnCancel(object s, RoutedEventArgs e) { Close(); }

        void OnOk(object s, RoutedEventArgs e)
        {
            Err.Visibility = Visibility.Collapsed;
            StatusL.Text = "潮汐密钥派生中（PBKDF2 600,000 轮）…";
            IsEnabled = false;

            string password = Pw.Password;
            string path = _exePath;

            Task.Run(() =>
            {
                // 阶段1：派生 + 验证
                byte[] vaultBytes;
                try { vaultBytes = File.ReadAllBytes(path + TideVault.VaultExt); }
                catch (Exception ex) { return Fail("读取封印失败：" + ex.Message); }

                TideKeys keys;
                try { keys = TideCore.LockKeys(password); }
                catch (Exception ex) { return Fail("密钥派生失败：" + ex.Message); }

                // 阶段2：解密（在后台完成重密钥验证）
                TideVault.VaultInfo info;
                try { info = TideVault.OpenVault(keys, vaultBytes); }
                catch (CryptographicException) { return Fail("PASSWORD_WRONG"); }
                catch (Exception ex) { return Fail("封印解析失败：" + ex.Message); }

                // 阶段3：还原 → 运行 → 等待 → 重新封印
                var pending = path + ".tidepending";
                try
                {
                    try { File.Delete(pending); } catch { }
                    File.Move(path, pending);
                    File.WriteAllBytes(path, info.PlainBytes);
                }
                catch (Exception ex) { return Fail("还原文件失败：" + ex.Message); }

                SetStatus("已解锁，正在启动…");

                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = path,
                        WorkingDirectory = Path.GetDirectoryName(path) ?? "",
                        UseShellExecute = true
                    };
                    using var proc = System.Diagnostics.Process.Start(psi);
                    if (proc == null) { return Fail("目标启动失败"); }
                    proc.WaitForExit();
                }
                catch (Exception ex) { return Fail("启动失败：" + ex.Message); }

                SetStatus("目标已退出，正在重新封印…");

                try
                {
                    byte[] again = File.ReadAllBytes(path);
                    var iv1 = RandomNumberGenerator.GetBytes(12);
                    var iv2 = RandomNumberGenerator.GetBytes(12);
                    var vault2 = TideVault.BuildVault(keys, again, Path.GetFileName(path), iv1, iv2);
                    File.WriteAllBytes(path + TideVault.VaultExt, vault2);

                    // stub 复位
                    var stub = LockEngine.StubTemplatePath;
                    if (File.Exists(stub)) File.Copy(stub, path, true);
                    try { File.Delete(pending); } catch { }
                }
                catch (Exception ex) { return Fail("重新封印失败，请打开 TideLock 检查：" + ex.Message); }

                Dispatcher.Invoke(() => Close());
                return true;
            });
        }

        bool Fail(string msg) => Dispatcher.Invoke(() =>
        {
            IsEnabled = true;
            StatusL.Text = "";
            if (msg == "PASSWORD_WRONG")
            {
                Err.Visibility = Visibility.Visible;
                Pw.SelectAll();
                Pw.Focus();
            }
            else
            {
                MessageBox.Show(msg, "TideLock 看门", MessageBoxButton.OK, MessageBoxImage.Error);
                Err.Visibility = Visibility.Collapsed;
            }
            return false;
        });

        void SetStatus(string s) => Dispatcher.Invoke(() => StatusL.Text = s);
    }
}
