// ============================================================
//  GuardWindow —— 极简解锁窗（MD3）
//  应用名 + 密码圆点 + 数字键盘（物理键盘同步）
// ============================================================
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TideLock
{
    public partial class GuardWindow : Window
    {
        readonly string _exePath;
        readonly StringBuilder _pw = new StringBuilder();
        readonly Border[] _dots = new Border[8];
        bool _busy = false;
        public bool Invalid;

        public GuardWindow(string exePath)
        {
            InitializeComponent();
            _exePath = exePath;

            var hint = LockEngine.ReadHint(exePath);
            if (!string.IsNullOrEmpty(hint)) { HintL.Text = "提示：" + hint; HintL.IsVisible = true; }

            var vault = exePath + TideVault.VaultExt;
            if (!File.Exists(vault))
            {
                Invalid = true;      // 由调用方决定不 Show，避免 Close 后再 Show 崩溃
                return;
            }

            AppName.Text = Path.GetFileNameWithoutExtension(exePath);
            var bmp = AppScanner.GetIcon(exePath, 48);
            if (bmp != null) AppIcon.Source = bmp; else AppIcon.IsVisible = false;

            BuildDots();
            BuildPad();
            Opened += (_, _) => Focus();
        }

        void BuildDots()
        {
            for (int i = 0; i < _dots.Length; i++)
            {
                var d = new Border
                {
                    Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
                    BorderBrush = (IBrush)Application.Current.FindResource("Brush.Outline"),
                    BorderThickness = new Thickness(1.5),
                    Background = Brushes.Transparent,
                    Margin = new Thickness(8, 0, 8, 0)
                };
                Dots.Children.Add(d);
                _dots[i] = d;
            }
        }

        void RefreshDots()
        {
            var filled = (IBrush)Application.Current.FindResource("Brush.Primary");
            for (int i = 0; i < _dots.Length; i++)
                _dots[i].Background = i < _pw.Length ? filled : Brushes.Transparent;
        }

        void BuildPad()
        {
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "", "0", "⌫" };
            foreach (var k in keys)
            {
                if (k == "") { Pad.Children.Add(new Border()); continue; }
                var b = new Button
                {
                    Classes = { "keypad" },
                    Content = k,
                    Height = 60,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Margin = new Thickness(5, 4, 5, 4),
                    FontSize = k == "⌫" ? 16 : 22,
                    Tag = k
                };
                b.Click += OnPadKey;
                Pad.Children.Add(b);
            }
        }

        void OnPadKey(object s, RoutedEventArgs e)
        {
            if (_busy) return;
            var k = (string)((Button)s).Tag;
            if (k == "⌫") { if (_pw.Length > 0) _pw.Length--; }
            else _pw.Append(k[0]);
            RefreshDots();
            if (_pw.Length > 0) { StatusL.Text = " "; StatusL.Foreground = (IBrush)Application.Current.FindResource("Brush.OnSurfaceVariant"); }
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (_busy) return;
            var k = e.Key;
            if (k >= Key.D0 && k <= Key.D9) _pw.Append((char)('0' + (k - Key.D0)));
            else if (k >= Key.NumPad0 && k <= Key.NumPad9) _pw.Append((char)('0' + (k - Key.NumPad0)));
            else if (k == Key.Back) { if (_pw.Length > 0) _pw.Length--; }
            else if (k == Key.Enter) { TryUnlock(); e.Handled = true; return; }
            else if (k == Key.Escape) { Close(); e.Handled = true; return; }
            else return;
            RefreshDots();
            StatusL.Text = " ";
            StatusL.Foreground = (IBrush)Application.Current.FindResource("Brush.OnSurfaceVariant");
            e.Handled = true;
        }

        void OnCancel(object s, RoutedEventArgs e) => Close();

        void SetStatus(string text, bool error = false)
        {
            StatusL.Text = text;
            StatusL.Foreground = (IBrush)Application.Current.FindResource(error ? "Brush.Error" : "Brush.OnSurfaceVariant");
        }

        void TryUnlock()
        {
            if (_busy) return;
            if (_pw.Length < 4) { SetStatus("密码至少 4 位", error: true); return; }
            _busy = true;
            SetStatus("潮汐密钥派生中…");

            string password = _pw.ToString();
            string path = _exePath;
            Task.Run(() =>
            {
                byte[] vaultBytes;
                try { vaultBytes = File.ReadAllBytes(path + TideVault.VaultExt); }
                catch (Exception ex) { return Fail("读取封印失败：" + ex.Message); }

                TideVault.VaultInfo info;
                try { info = TideVault.OpenVault(TideCore.LockKeys(password), vaultBytes); }
                catch (CryptographicException) { return Fail("PASSWORD_WRONG"); }
                catch (Exception ex) { return Fail("封印解析失败：" + ex.Message); }

                Dispatcher.UIThread.Post(() => SetStatus("已解锁，正在启动…"));

                var pending = path + ".tidepending";
                try
                {
                    try { File.Delete(pending); } catch { }
                    File.Move(path, pending);
                    File.WriteAllBytes(path, info.PlainBytes);
                }
                catch (Exception ex) { return Fail("还原文件失败：" + ex.Message); }

                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = path,
                        WorkingDirectory = Path.GetDirectoryName(path) ?? "",
                        UseShellExecute = true
                    };
                    using var proc = System.Diagnostics.Process.Start(psi);
                    if (proc == null) return Fail("目标启动失败");
                    proc.WaitForExit();
                }
                catch (Exception ex) { return Fail("启动失败：" + ex.Message); }

                Dispatcher.UIThread.Post(() => SetStatus("目标已退出，正在重新封印…"));

                try
                {
                    byte[] again = File.ReadAllBytes(path);
                    var iv1 = RandomNumberGenerator.GetBytes(12);
                    var iv2 = RandomNumberGenerator.GetBytes(12);
                    var keys = TideCore.LockKeys(password);
                    var vault2 = TideVault.BuildVault(keys, again, Path.GetFileName(path), iv1, iv2);
                    File.WriteAllBytes(path + TideVault.VaultExt, vault2);

                    var stub = LockEngine.StubTemplatePath;
                    if (File.Exists(stub)) File.Copy(stub, path, true);
                    try { File.Delete(pending); } catch { }
                }
                catch (Exception ex) { return Fail("重新封印失败，请打开 TideLock 检查：" + ex.Message); }

                Dispatcher.UIThread.Post(Close);
                return true;
            });
        }

        bool Fail(string msg) => Dispatcher.UIThread.Invoke(() =>
        {
            _busy = false;
            if (msg == "PASSWORD_WRONG")
            {
                SetStatus("密码不正确", error: true);
                _pw.Clear();
                RefreshDots();
            }
            else MsgDialog.Show(msg, error: true);
            return false;
        });
    }
}
