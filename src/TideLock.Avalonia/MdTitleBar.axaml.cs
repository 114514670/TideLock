using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace TideLock
{
    // 自定义标题栏（MD3）：自绘最小化/最大化/关闭；平台不支持扩展客户区时自动回退系统标题栏
    public partial class MdTitleBar : UserControl
    {
        readonly Spinner _minSpin, _maxSpin, _closeSpin;

        public MdTitleBar()
        {
            InitializeComponent();
            _minSpin = Wire(MinBtn);
            _maxSpin = Wire(MaxBtn);
            _closeSpin = Wire(CloseBtn);
        }

        Window Win => TopLevel.GetTopLevel(this) as Window;

        static Spinner Wire(Button b)
        {
            var spinner = new Spinner();
            // 旋转挂在 14×14 的正方形 Grid 上：几何字形在网格内居中 authored，
            // 所以"正方形中心"恒等于"字形视觉中心"，不会再出现绕偏心打转
            if (b.Content is Grid g)
            {
                g.RenderTransformOrigin = RelativePoint.Center;
                g.RenderTransform = spinner.Rt;
            }
            b.PointerEntered += (_, _) => spinner.To(-360);   // 向左转一圈
            b.PointerExited += (_, _) => spinner.To(0);        // 反向转回（向右一圈）
            return spinner;
        }

        /// <summary>
        /// 给窗口启用"扩展客户区 + 自绘标题栏"。任何平台异常都回退到系统标题栏（隐藏自绘栏），
        /// 绝不因为美化导致窗口拖不动或界面异常。
        /// </summary>
        public static void Attach(Window w, MdTitleBar bar, bool showMinMax = true)
        {
            if (w == null) return;
            try
            {
                if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("仅 Windows 使用扩展客户区");
                w.ExtendClientAreaToDecorationsHint = true;
                w.ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.NoChrome;
                w.ExtendClientAreaTitleBarHeightHint = 48;
                if (bar != null) { bar.IsVisible = true; bar.SetShowMinMax(showMinMax); }
            }
            catch (Exception ex)
            {
                App.LogError("TitleBar", ex);
                try { w.ExtendClientAreaToDecorationsHint = false; } catch { }
                if (bar != null) bar.IsVisible = false;      // 回退：交给系统标题栏
            }
        }

        public void SetShowMinMax(bool show)
        {
            MinBtn.IsVisible = show;
            MaxBtn.IsVisible = show;
        }

        void OnDrag(object s, PointerPressedEventArgs e)
        {
            if (DialogHost.InsideButton(e.Source)) return;
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) Win?.BeginMoveDrag(e);
        }

        void OnMin(object s, Avalonia.Interactivity.RoutedEventArgs e)
        {
            var w = Win; if (w != null) w.WindowState = WindowState.Minimized;
        }

        void OnMax(object s, Avalonia.Interactivity.RoutedEventArgs e)
        {
            var w = Win; if (w == null) return;
            w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        void OnClose(object s, Avalonia.Interactivity.RoutedEventArgs e) => Win?.Close();

        /// <summary>图标整圈旋转：悬停 -360°，离开回 0°（视觉上反向右转一圈）</summary>
        sealed class Spinner
        {
            public readonly RotateTransform Rt = new RotateTransform(0);
            DispatcherTimer _timer;
            double _from, _to;
            DateTime _start;

            public void To(double angle)
            {
                _timer?.Stop();
                _from = Rt.Angle;
                _to = angle;
                _start = DateTime.UtcNow;
                _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                _timer.Tick += (_, _) =>
                {
                    double p = Math.Min(1.0, (DateTime.UtcNow - _start).TotalMilliseconds / 420.0);
                    double eased = 1 - Math.Pow(1 - p, 3);
                    Rt.Angle = _from + (_to - _from) * eased;
                    if (p >= 1.0) { Rt.Angle = _to; _timer.Stop(); _timer = null; }
                };
                _timer.Start();
            }
        }
    }
}
