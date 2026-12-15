using System;
using Avalonia.Controls;
using Avalonia.Threading;

namespace TideLock
{
    // 进度窗：置顶 + 禁用 owner；结束一律 Finish()，owner 必定恢复可用
    public partial class BusyWindow : Window
    {
        Window _owner;
        bool _ownerDisabled;
        bool _finished;

        public BusyWindow(string text)
        {
            InitializeComponent();
            Main.Text = text;
        }

        /// <summary>显示进度窗（非平台模态，调用方继续 await 后台任务）</summary>
        public static BusyWindow Show(string text, Window owner)
        {
            var w = new BusyWindow(text);
            w._owner = owner;
            try
            {
                w.Topmost = true;
                if (owner != null && owner.IsVisible)
                {
                    w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                    w.Show(owner);
                    if (owner.IsEnabled) { owner.IsEnabled = false; w._ownerDisabled = true; }
                }
                else
                {
                    w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    w.Show();
                }
                w.Activate();
                Motion.Enter(w, 0, 0, 0.96, 160);
            }
            catch (Exception ex)
            {
                // 显示失败不能拖死调用方：直接返回一个"已结束"的实例，后续 Finish 无副作用
                App.LogError("Busy", ex);
                w._finished = true;
                try { w.Close(); } catch { }
            }
            return w;
        }

        /// <summary>幂等关闭：恢复 owner 后关闭自己</summary>
        public void Finish()
        {
            if (_finished) return;
            _finished = true;
            RestoreOwner();
            try { Close(); } catch (Exception ex) { App.LogError("BusyClose", ex); }
        }

        protected override void OnClosed(EventArgs e)
        {
            RestoreOwner();
            base.OnClosed(e);
        }

        void RestoreOwner()
        {
            if (!_ownerDisabled) return;
            _ownerDisabled = false;
            try { if (_owner != null) { _owner.IsEnabled = true; _owner.Activate(); } } catch { }
        }

        public void UpdateStatus(string s)
        {
            if (_finished) return;
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => UpdateStatus(s)); return; }
            Main.Text = s;
        }

        /// <summary>pct &lt; 0 表示不确定进度</summary>
        public void SetProgress(double pct)
        {
            if (_finished) return;
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => SetProgress(pct)); return; }
            if (pct < 0)
            {
                Prog.IsIndeterminate = true;
                PctText.Text = "";
                return;
            }
            if (pct > 100) pct = 100;
            Prog.IsIndeterminate = false;
            Prog.Value = pct;
            PctText.Text = pct.ToString("F0") + "%";
        }

        /// <summary>长任务进度（如 "42% · 210 MB / 500 MB"）</summary>
        public void UpdateProgress(long done, long total)
        {
            if (_finished) return;
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => UpdateProgress(done, total)); return; }
            if (total <= 0) return;
            double pct = Math.Min(100, done * 100.0 / total);
            SetProgress(pct);
            Detail.Text = $"{pct:F0}% · {done / 1048576.0:F1} MB / {total / 1048576.0:F1} MB";
        }

        public void SetDetail(string s)
        {
            if (_finished) return;
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => SetDetail(s)); return; }
            Detail.Text = s;
        }
    }
}
