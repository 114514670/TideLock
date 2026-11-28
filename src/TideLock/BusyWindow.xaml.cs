using System.Windows;

namespace TideLock
{
    public partial class BusyWindow : Window
    {
        public BusyWindow(string text)
        {
            InitializeComponent();
            Main.Text = text;
        }

        public void UpdateStatus(string s) => Main.Text = s;
    }
}
