using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace TideLock
{
    // 统一动效库：淡入 + 位移 / 缩放 / 抖动 / 呼吸。
    // 全部用 DispatcherTimer 直接插值，保证一定走到终态，不会因动画时钟问题留下隐形控件。
    public static class Motion
    {
        /// <summary>入场：淡入 + 位移 + 缩放（ease-out cubic）</summary>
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

        /// <summary>
        /// 左右抖动：用于错误反馈（密码错误、校验失败）。
        /// 衰减正弦位移，动画结束严格归零，不残留 RenderTransform。
        /// </summary>
        public static void Shake(Control c, int durationMs = 420, double amplitude = 9)
        {
            if (c == null) return;
            var translate = new TranslateTransform(0, 0);
            c.RenderTransformOrigin = RelativePoint.Center;
            c.RenderTransform = translate;

            var start = DateTime.UtcNow;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (_, _) =>
            {
                double p = Math.Clamp((DateTime.UtcNow - start).TotalMilliseconds / durationMs, 0, 1);
                // 5 个来回的衰减正弦
                double damp = 1 - p;
                translate.X = Math.Sin(p * Math.PI * 10) * amplitude * damp;
                if (p >= 1) { timer.Stop(); translate.X = 0; }
            };
            timer.Start();
        }

        /// <summary>
        /// 呼吸脉冲：轻微缩放来回一次（按钮点击、状态确认的轻反馈）。
        /// </summary>
        public static void Pulse(Control c, double peak = 1.05, int durationMs = 260)
        {
            if (c == null) return;
            var scale = new ScaleTransform(1, 1);
            c.RenderTransformOrigin = RelativePoint.Center;
            c.RenderTransform = scale;

            var start = DateTime.UtcNow;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) =>
            {
                double p = Math.Clamp((DateTime.UtcNow - start).TotalMilliseconds / durationMs, 0, 1);
                double s = 1 + (peak - 1) * Math.Sin(p * Math.PI);   // 0→peak→1
                scale.ScaleX = scale.ScaleY = s;
                if (p >= 1) { timer.Stop(); scale.ScaleX = scale.ScaleY = 1; }
            };
            timer.Start();
        }
    }
}
