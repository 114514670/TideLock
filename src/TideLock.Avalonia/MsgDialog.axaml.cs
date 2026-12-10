using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace TideLock
{
    // MD3 对话框（替代 MessageBox）
    public partial class MsgDialog : Window
    {
        public MsgDialog()
        {
            InitializeComponent();
        }

        public static void Show(string text, string title = "TideLock", bool error = false, bool cancel = false, Window owner = null)
        {
            var dlg = new MsgDialog();
            dlg.TitleText.Text = title;
            dlg.BodyText.Text = text;
            if (error) dlg.TitleText.Foreground = new SolidColorBrush(Color.Parse("#B3261E"));
            dlg.CancelBtn.IsVisible = cancel;
            owner ??= App.ActiveWindow;
            if (owner != null && owner.IsVisible) dlg.ShowDialog(owner);
            else dlg.Show();
        }

        public static async System.Threading.Tasks.Task<bool?> AskAsync(string text, string title, Window owner = null, string okText = "确定")
        {
            var dlg = new MsgDialog();
            dlg.TitleText.Text = title; dlg.BodyText.Text = text;
            dlg.CancelBtn.IsVisible = true;
            dlg.OkBtn.Content = okText;
            owner ??= App.ActiveWindow;
            if (owner != null && owner.IsVisible) return await dlg.ShowDialog<bool?>(owner);
            dlg.Show();
            return null;
        }

        void OnOk(object s, RoutedEventArgs e) => Close(true);
        void OnCancel(object s, RoutedEventArgs e) => Close(false);
    }
}
