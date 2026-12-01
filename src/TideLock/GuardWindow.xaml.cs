// ============================================================
//  GuardWindow —— 极简解锁窗（参考 Windows 凭据/PIN 弹窗）
//  应用名 + 密码圆点 + 数字键盘（物理键盘同步支持）
//  解锁 → 还原 → 运行 → 退出后自动重新封印
// ============================================================
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TideLock
{
    public partial class GuardWindow : Window
    {
        readonly string _exePath;
        readonly StringBuilder _pw = new StringBuilder();
        Border[] _dotCircles;
        bool _busy = false;

        public GuardWindow(string exePath)
        {
            InitializeComponent();
            _exePath = exePath;

            var vault = exePath + TideVault.VaultExt;
            if (!File.Exists(vault))
            {
                MessageBox.Show("找不到封印文件（.tidevault）。请用 TideLock 主程序处理。",
                    "TideLock", MessageBoxButton.OK, MessageBoxImage.Warning);
                Close();
                return;
            }

            AppName.Text = Path.GetFileNameWithoutExtension(exePath);
            Title = "解锁 · " + AppName.Text;
            var icon = AppScanner.GetIcon(exePath, 48);
            if (icon != null) AppIcon.Source = icon;
            else AppIcon.Visibility = Visibility.Collapsed;

            BuildDots(8);
            BuildPad();
            Focus();                       // 窗口直接吃物理键盘输入
        }

        // ---------- 圆点 ----------
        void BuildDots(int n)
        {
            _dotCircles = new Border[n];
            for (int i = 0; i < n; i++)
            {
                var b = new Border
                {
                    Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xB6, 0xB6, 0xC0)),
                    BorderThickness = new Thickness(1.4),
                    Background = Brushes.Transparent,
                    Margin = new Thickness(9, 0, 9, 0)
                };
                Dots.Children.Add(b);
                _dotCircles[i] = b;
            }
        }

        void RefreshDots()
        {
            for (int i = 0; i < _dotCircles.Length; i++)
            {
                bool filled = i < _pw.Length;
                var c = _dotCircles[i];
                if (filled && c.Background == Brushes.Transparent)
                    c.Background = new SolidColorBrush(Color.FromRgb(0x5B, 0x5B, 0x66));
                else if (!filled && c.Background != Brushes.Transparent)
                    c.Background = Brushes.Transparent;
            }
        }

        // ---------- 数字键盘 ----------
        void BuildPad()
        {
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "", "0", "⌫" };
            int idx = 0;
            foreach (var k in keys)
            {
                int row = idx / 3, col = idx % 3; idx++;
                if (k == "") continue;

                var btn = new Button
                {
                    Content = k,
                    FontSize = k == "⌫" ? 13 : 17,
                    FontWeight = k == "⌫" ? FontWeights.Normal : FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1E)),
                    Cursor = Cursors.Hand,
                    Margin = new Thickness(4, 3, 4, 3),
                    Tag = k
                };
                btn.Click += OnPadKey;
                Grid.SetRow(btn, row);
                Grid.SetColumn(btn, col);
                Pad.Children.Add(btn);
            }

            // 统一样式（WinUI3 数字键：浅底圆角 + 悬停加深）
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF))));
            style.Setters.Add(new Setter(Button.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Button.PaddingProperty, new Thickness(0)));
            style.Setters.Add(new Setter(FontFamilyProperty, new FontFamily("Segoe UI, Microsoft YaHei UI")));
            style.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            style.Setters.Add(new Setter(VerticalContentAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(Button.TemplateProperty, MakePadTemplate()));
            foreach (var b in Pad.Children) ((Button)b).Style = style;
        }

        static ControlTemplate MakePadTemplate()
        {
            string xaml = @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
                <Border x:Name='bd' Background='#FFFFFF' CornerRadius='7' BorderBrush='#E7E7EC' BorderThickness='1'>
                    <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='bd' Property='Background' Value='#F0F0F4'/>
                        <Setter TargetName='bd' Property='BorderBrush' Value='#D5D5DC'/>
                    </Trigger>
                    <Trigger Property='IsPressed' Value='True'>
                        <Setter TargetName='bd' Property='Background' Value='#E7E7EE'/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>";
            return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        void OnPadKey(object s, RoutedEventArgs e)
        {
            var k = (string)((Button)s).Tag;
            if (k == "⌫") { if (_pw.Length > 0) _pw.Length--; }
            else _pw.Append(k[0]);
            RefreshDots();
            if (!_busy) StatusL.Text = " ";
        }

        // ---------- 物理键盘 ----------
        void OnWinKeyDown(object s, KeyEventArgs e)
        {
            if (_busy) return;
            var k = e.Key;
            if (k >= Key.D0 && k <= Key.D9) { _pw.Append((char)('0' + (k - Key.D0))); }
            else if (k >= Key.NumPad0 && k <= Key.NumPad9) { _pw.Append((char)('0' + (k - Key.NumPad0))); }
            else if (k == Key.Back) { if (_pw.Length > 0) _pw.Length--; RefreshDots(); e.Handled = true; return; }
            else if (k == Key.Enter) { TryUnlock(); e.Handled = true; return; }
            else if (k == Key.Escape) { Close(); e.Handled = true; return; }
            else return;
            RefreshDots();
            StatusL.Text = " ";
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { try { DragMove(); } catch { } }
        void OnCancel(object s, RoutedEventArgs e) => Close();

        // ---------- 解锁（复用 GuardUnlockAndRun 全流程）----------
        void TryUnlock()
        {
            if (_pw.Length < 4) { StatusL.Text = "密码至少 4 位"; StatusL.Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0x6D, 0x6D)); return; }
            if (_busy) return;
            _busy = true;
            IsEnabled = true;

            string password = _pw.ToString();
            string path = _exePath;
            StatusL.Foreground = new SolidColorBrush(Color.FromRgb(0x9E, 0x9E, 0xA6));
            StatusL.Text = "潮汐密钥派生中…";

            Task.Run(() =>
            {
                byte[] vaultBytes;
                try { vaultBytes = File.ReadAllBytes(path + TideVault.VaultExt); }
                catch (Exception ex) { return Fail("读取封印失败：" + ex.Message); }

                TideKeys keys;
                try { keys = TideCore.LockKeys(password); }
                catch (Exception ex) { return Fail("密钥派生失败：" + ex.Message); }

                TideVault.VaultInfo info;
                try { info = TideVault.OpenVault(keys, vaultBytes); }
                catch (CryptographicException) { return Fail("PASSWORD_WRONG"); }
                catch (Exception ex) { return Fail("封印解析失败：" + ex.Message); }

                SetStatus("已解锁，正在启动…");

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

                SetStatus("目标已退出，正在重新封印…");

                try
                {
                    byte[] again = File.ReadAllBytes(path);
                    var iv1 = RandomNumberGenerator.GetBytes(12);
                    var iv2 = RandomNumberGenerator.GetBytes(12);
                    var vault2 = TideVault.BuildVault(keys, again, Path.GetFileName(path), iv1, iv2);
                    File.WriteAllBytes(path + TideVault.VaultExt, vault2);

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
            _busy = false;
            if (msg == "PASSWORD_WRONG")
            {
                StatusL.Text = "密码不正确";
                StatusL.Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0x6D, 0x6D));
                _pw.Clear();
                RefreshDots();
            }
            else
            {
                MessageBox.Show(msg, "TideLock 看门", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return false;
        });

        void SetStatus(string s) => Dispatcher.Invoke(() => StatusL.Text = s);
    }
}
