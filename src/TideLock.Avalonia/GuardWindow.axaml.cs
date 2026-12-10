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
        int _fails = 0;                 // 连续失败次数 → 递增等待，拖慢暴力尝试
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
            Opened += (_, _) => Focus();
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
            // 字符输入统一走 TextInput（支持字母/符号/输入法，与"设置密码"允许任意字符保持一致）
            if (k == Key.Back) { if (_pw.Length > 0) _pw.Length--; }
            else if (k == Key.Enter) { TryUnlock(); e.Handled = true; return; }
            else if (k == Key.Escape) { Close(); e.Handled = true; return; }
            else return;
            RefreshDots();
            StatusL.Text = " ";
            StatusL.Foreground = (IBrush)Application.Current.FindResource("Brush.OnSurfaceVariant");
            e.Handled = true;
        }

        void OnTextInput(object s, TextInputEventArgs e)
        {
            if (_busy || string.IsNullOrEmpty(e.Text)) return;
            foreach (var ch in e.Text)
            {
                if (char.IsControl(ch)) continue;
                if (_pw.Length >= 64) break;
                _pw.Append(ch);
            }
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
            if (_fails >= 5)
            {
                int wait = _fails >= 15 ? 15000 : _fails >= 10 ? 6000 : 2500;
                SetStatus("尝试次数过多，请稍候…");
                Task.Delay(wait).ContinueWith(_ => Dispatcher.UIThread.Post(() => { _busy = false; TryUnlock(); }));
                return;
            }
            SetStatus("潮汐密钥派生中…");

            string password = _pw.ToString();
            string path = _exePath;
            Task.Run(() =>
            {
                try
                {
                    App.RunningGuards++;
                    // 统一走 LockEngine（含启动失败回滚：还原看门，不留未保护状态）
                    LockEngine.GuardUnlockAndRun(path, password, s2 => Dispatcher.UIThread.Post(() => SetStatus(s2)));
                    Dispatcher.UIThread.Post(Close);
                }
                catch (CryptographicException) { Fail("PASSWORD_WRONG"); }
                catch (Exception ex) { Fail("解锁失败：" + ex.Message); }
                finally { App.RunningGuards--; }
            });
        }

        bool Fail(string msg) => Dispatcher.UIThread.Invoke(() =>
        {
            _busy = false;
            if (msg == "PASSWORD_WRONG")
            {
                _fails++;
                SetStatus(_fails >= 5 ? $"密码不正确（已失败 {_fails} 次，再次尝试需等待）" : "密码不正确", error: true);
                _pw.Clear();
                RefreshDots();
            }
            else MsgDialog.Show(msg, error: true);
            return false;
        });
    }
}
