using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace TideLock
{
    // 统一入场动效：淡入 + 位移 / 缩放。
    // 用 DispatcherTimer 直接插值，保证一定走到终态（Opacity=1），不会因动画时钟问题留下隐形控件。
    public static class Motion
    {
        public static void Enter(Control c, int delayMs = 0, double fromY = 12, double fromScale = 1, int durationMs = 260)
        {
            if (c == null) return;

            var translate = new TranslateTransform(0, fromY);
            var scale = new ScaleTransform(fromScale, fromScale);
            c.RenderTransformOrigin = RelativePoint.Center;
            c.RenderTransform = new TransformGroup { Children = { translate, scale } };
            c.Opacity = 0;

            var start = DateTime.UtcNow;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) =>
            {
                double elapsed = (DateTime.UtcNow - start).TotalMilliseconds;
                double p = durationMs <= 0 ? 1 : Math.Clamp((elapsed - delayMs) / durationMs, 0, 1);
                double e = 1 - Math.Pow(1 - p, 3);      // ease-out cubic

                c.Opacity = e;
                translate.Y = fromY * (1 - e);
                double s = 1 + (fromScale - 1) * (1 - e);
                scale.ScaleX = s;
                scale.ScaleY = s;

                if (p >= 1)
                {
                    timer.Stop();
                    c.Opacity = 1;
                    translate.Y = 0;
                    scale.ScaleX = scale.ScaleY = 1;
                }
            };
            timer.Start();
        }

        /// <summary>小元素弹出（圆点、徽章）</summary>
        public static void PopIn(Control c, int delayMs = 0) => Enter(c, delayMs, 0, 0.6, 180);

        /// <summary>
        /// 面板子项逐个展开（自上而下）。所有页面通用：设置卡片、关于区块、应用列表、解锁键盘…
        /// </summary>
        public static void Cascade(Panel p, int stepMs = 45, double fromY = 16, int durationMs = 240, int capMs = 420)
        {
            if (p == null) return;
            int i = 0;
            foreach (var c in p.Children)
                if (c is Control ctl) Enter(ctl, Math.Min(i++ * stepMs, capMs), fromY, 1, durationMs);
        }
    }
}
