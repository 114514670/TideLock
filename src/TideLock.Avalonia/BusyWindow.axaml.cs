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
    }
}
