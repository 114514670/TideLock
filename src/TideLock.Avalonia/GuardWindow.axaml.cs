// ============================================================
//  GuardWindow —— 解锁窗（MD3）
//  · 无数字键盘：纯键盘输入；一个字符 = 一个实心圆点；
//    退格只把圆点变空心框（保留槽位）
//  · 密码正确后：圆点淡出，密码区显示 WinUI3 风格不确定进度条（循环）
//  · 应用已启动 或 3 秒倒计时结束 → 关闭本窗口，余下重封由后台完成
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace TideLock
{
    public partial class GuardWindow : Window
    {
        readonly string _exePath, _vault;
        readonly IBrush _filled, _outline;
        readonly List<Border> _dots = new List<Border>();
        double _pitch = 20;          // 圆点间距（长密码自动压缩）
        bool _busy, _working;
        // 进程级失败计数：关闭窗口重开不会清零，避免暴力破解者靠反复开关窗口绕过限流。
        static int _fails;
        bool _closed;

        DispatcherTimer _closeTimer;     // 3 秒强制关窗
        DispatcherTimer _barTimer;       // 不确定进度条循环
        double _barPhase, _trackW, _segW;

        public bool Invalid;

        public GuardWindow(string exePath)
        {
            InitializeComponent();
            _exePath = exePath;
            // 兼容旧版 .tidevault 封印：旧封印没有 .TideLock 文件，
            // 若硬编码新后缀会导致「封印存在但密码永远验证失败」。
            _vault = TideVault.ExistingVault(exePath) ?? (exePath + TideVault.VaultExt);
            _filled = (IBrush)Application.Current.FindResource("Brush.Primary");
            _outline = (IBrush)Application.Current.FindResource("Brush.Outline");

            var hint = LockEngine.ReadHint(exePath);
            if (!string.IsNullOrEmpty(hint)) { HintL.Text = "提示：" + hint; HintL.IsVisible = true; }

            if (!File.Exists(_vault) && !File.Exists(exePath + TideVault.LegacyVaultExt))
            {
                Invalid = true;      // 由调用方决定不 Show，避免 Close 后再 Show 崩溃
                return;
            }

            AppName.Text = Path.GetFileNameWithoutExtension(exePath);
            var bmp = AppScanner.GetIcon(exePath, 48);
            if (bmp != null) AppIcon.Source = bmp; else AppIcon.IsVisible = false;

            Opened += (_, _) =>
            {
                Input.Focus();
                Motion.Enter(this, 0, 8, 0.97, 200);   // 窗口轻微入场
            };
        }

        // ---------- 圆点槽位 ----------
        void OnInputChanged(object s, TextChangedEventArgs e)
        {
            int n = Input.Text?.Length ?? 0;
            EnsureSlots(n);
            Placeholder.IsVisible = _dots.Count == 0;
            if (!_busy) SetStatus(" ");
        }

        void EnsureSlots(int n)
        {
            while (_dots.Count < n)
            {
                var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5) };
                DotsCanvas.Children.Add(dot);
                _dots.Add(dot);
                Motion.PopIn(dot);          // 每输入一位：圆点弹出
            }
            LayoutSlots();
            for (int i = 0; i < _dots.Count; i++) FillDot(_dots[i], i < n);
        }

        void LayoutSlots()
        {
            int count = _dots.Count;
            _pitch = count <= 14 ? 20 : Math.Max(9, 300.0 / count);
            for (int i = 0; i < count; i++)
            {
                Canvas.SetLeft(_dots[i], i * _pitch);
                Canvas.SetTop(_dots[i], 8);
            }
            double w = count * _pitch;
            DotsCanvas.Width = w;
            Track.Width = w;
            LenL.IsVisible = count > 24;
            LenL.Text = count > 24 ? $"已输入 {count} 位" : "";
        }

        void FillDot(Border dot, bool filled)
        {
            dot.Background = filled ? _filled : Brushes.Transparent;
            dot.BorderBrush = _outline;
            dot.BorderThickness = filled ? new Thickness(0) : new Thickness(1.5);
        }

        // ---------- 解锁 ----------
        async void TryUnlock()
        {
            if (_busy || _working || Invalid) return;
            var pw = Input.Text ?? "";
            if (pw.Length < 4) { SetStatus("密码至少 4 位", error: true); Input.Focus(); return; }

            _busy = true;
            UnlockBtn.IsEnabled = false;

            if (_fails >= 5)
            {
                int wait = _fails >= 15 ? 15000 : _fails >= 10 ? 6000 : 2500;
                SetStatus("尝试次数过多，请稍候…");
                await Task.Delay(wait);
                if (_closed) return;                 // 等待期间用户已关窗，别再碰控件
                _busy = false;
                UnlockBtn.IsEnabled = true;
                SetStatus("可以重新输入密码了");
                Input.Focus();
                return;
            }

            SetStatus("正在校验密码…");
            bool ok;
            try { ok = await Task.Run(() => TideVault.TryVerifyFile(TideCore.LockKeys(pw), _vault)); }
            catch (Exception ex) { App.LogError("GuardVerify", ex); ok = false; }
            if (_closed) return;                     // 校验期间用户已关窗
            if (!ok) { FailWrong(); return; }

            // 密码正确：圆点淡出 → 密码区循环显示不确定进度条；3 秒兜底关窗
            _working = true;
            Input.IsReadOnly = true;
            SetStatus("密码正确，正在解锁…");
            HideDots();
            StartIndeterminate();
            ArmCloseTimer();
            _fails = 0;   // 验证成功：清除进程级失败计数

            var path = _exePath;
            _ = Task.Run(() =>
            {
                try
                {
                    LockEngine.GuardUnlockAndRun(path, pw,
                        s2 => Dispatcher.UIThread.Post(() =>
                        {
                            if (_closed) return;
                            SetStatus(s2);
                            if (s2.Contains("正在打开") || s2.Contains("正在启动"))
                                _ = Task.Delay(320).ContinueWith(_ => Dispatcher.UIThread.Post(CloseOnce));
                        }),
                        (done, total) => Dispatcher.UIThread.Post(() => { if (!_closed) SetProgress(done, total); }));

                    Dispatcher.UIThread.Post(() =>
                    {
                        CloseOnce();
                        // 独立看门实例（没有主窗口）在重封完成后退出进程
                        if (App.MainWin == null) Dispatcher.UIThread.Post(() => Environment.Exit(0));
                    });
                }
                catch (CryptographicException)
                {
                    Dispatcher.UIThread.Post(() => { if (!_closed) { _working = false; Input.IsReadOnly = false; FailWrong(); } });
                }
                catch (Exception ex)
                {
                    Dispatcher.UIThread.Post(() => { if (!_closed) { _working = false; Input.IsReadOnly = false; Fail("解锁失败：" + ex.Message); } });
                }
            });
        }

        // 圆点淡出（被进度条接管）
        void HideDots()
        {
            foreach (var d in _dots) FadeOutDot(d);
            _dots.Clear();
            Placeholder.IsVisible = false;
            LenL.IsVisible = false;
        }

        void FadeOutDot(Border dot)
        {
            var start = DateTime.UtcNow;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) =>
            {
                double p = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / 140.0);
                dot.Opacity = 1 - p;
                if (p >= 1) { timer.Stop(); DotsCanvas.Children.Remove(dot); }
            };
            timer.Start();
        }

        // WinUI3 风格不确定进度条：一小段在密码区从左到右循环滑动
        void StartIndeterminate()
        {
            _trackW = Math.Max(140, DotsCanvas.Width);
            _segW = Math.Max(36, _trackW * 0.32);
            Track.Width = _trackW;
            Track.IsVisible = true;
            Sweep.IsVisible = true;
            Sweep.Width = _segW;
            _barPhase = 0;

            _barTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _barTimer.Tick += (_, _) =>
            {
                _barPhase += 0.016 / 1.15;             // 1.15 秒一轮
                if (_barPhase > 1) _barPhase -= 1;
                double e = _barPhase * _barPhase * (3 - 2 * _barPhase);   // smoothstep
                Sweep.Margin = new Thickness((_trackW - _segW) * e, 0, 0, 0);
                Sweep.Opacity = Math.Min(1, Math.Min(_barPhase, 1 - _barPhase) * 8);  // 两端淡入淡出
            };
            _barTimer.Start();
        }

        void ArmCloseTimer()
        {
            if (_closeTimer != null) return;
            _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _closeTimer.Tick += (_, _) => { _closeTimer.Stop(); _closeTimer = null; CloseOnce(); };
            _closeTimer.Start();
        }

        void CloseOnce()
        {
            if (_closed) return;
            _closed = true;
            try { Close(); } catch { }
        }

        protected override void OnClosed(EventArgs e)
        {
            _closeTimer?.Stop(); _closeTimer = null;
            _barTimer?.Stop(); _barTimer = null;
            base.OnClosed(e);
        }

        void FailWrong()
        {
            _busy = false;
            UnlockBtn.IsEnabled = true;
            Prog.IsVisible = false;
            _fails++;
            SetStatus(_fails >= 5
                ? $"密码不正确（已失败 {_fails} 次，再次尝试需等待）"
                : "密码不正确", error: true);
            Motion.Shake(Card);                 // 错误抖动反馈
            Input.Text = "";        // TextChanged → 所有槽位变空心框
            Input.Focus();
        }

        bool Fail(string msg)
        {
            _busy = false;
            _closeTimer?.Stop(); _closeTimer = null;    // 失败时不要被 3 秒兜底强行关窗
            UnlockBtn.IsEnabled = true;
            Prog.IsVisible = false;
            SetStatus(msg, error: true);
            MsgDialog.Show(msg, error: true);
            Input.Focus();
            return false;
        }

        void SetStatus(string text, bool error = false)
        {
            StatusL.Text = text;
            StatusL.Foreground = (IBrush)Application.Current.FindResource(error ? "Brush.Error" : "Brush.OnSurfaceVariant");
            if (text.Contains("打开") || text.Contains("启动")) Prog.IsVisible = false;
        }

        void SetProgress(long done, long total)
        {
            if (total <= 0) return;
            Prog.IsVisible = true;
            Prog.IsIndeterminate = false;
            Prog.Value = Math.Min(100, done * 100.0 / total);
        }

        // ---------- 窗口交互 ----------
        void OnUnlock(object s, RoutedEventArgs e) => TryUnlock();

        void OnCardPressed(object s, PointerPressedEventArgs e)
        {
            if (DialogHost.InsideButton(e.Source)) return;
            Input.Focus();
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { e.Handled = true; CloseOnce(); return; }
            if (e.Key == Key.Enter) { e.Handled = true; TryUnlock(); return; }
            if (_busy || _working) return;
            if (e.Key == Key.Back)     // 焦点不在输入框时的兜底退格
            {
                var t = Input.Text ?? "";
                if (t.Length > 0) Input.Text = t.Substring(0, t.Length - 1);
                Input.Focus();
                e.Handled = true;
            }
        }

        void OnCancel(object s, RoutedEventArgs e) => CloseOnce();
    }
}
