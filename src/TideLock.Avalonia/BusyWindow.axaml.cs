using System;
using Avalonia.Controls;

namespace TideLock
{
    public partial class BusyWindow : Window
    {
        public BusyWindow(string text)
        {
            InitializeComponent();
            Main.Text = text;
        }

        /// <summary>模态展示（不阻塞调用方继续 await 后台任务），返回窗口以便 Close()</summary>
        public static BusyWindow Show(string text, Window owner)
        {
            var w = new BusyWindow(text);
            if (owner != null && owner.IsVisible) _ = w.ShowDialog(owner);
            else w.Show();
            return w;
        }

        public void UpdateStatus(string s) => Main.Text = s;

        public void SetProgress(double pct)
        {
            if (pct < 0) { Prog.IsIndeterminate = true; return; }
            Prog.IsIndeterminate = false;
            Prog.Value = pct;
        }

        /// <summary>长任务进度文案（如"42% · 210MB / 500MB"）</summary>
        public void UpdateProgress(long done, long total)
        {
            if (total > 0)
            {
                SetProgress(Math.Min(100, done * 100.0 / total));
                Main.Text = $"{Math.Min(100, done * 100.0 / total):F0}% · {done / 1048576.0:F0}MB / {total / 1048576.0:F0}MB";
            }
        }
    }
}
