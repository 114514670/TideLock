using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace TideLock
{
    // MD3 对话框（替代 MessageBox）：置顶显示，永不阻塞 UI 线程
    public partial class MsgDialog : Window
    {
        public bool Ok;

        public MsgDialog()
        {
            InitializeComponent();
        }

        public static void Show(string text, string title = "TideLock", bool error = false, bool cancel = false, Window owner = null)
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => Show(text, title, error, cancel, owner));
                return;
            }
            var dlg = new MsgDialog();
            dlg.TitleText.Text = title;
            dlg.BodyText.Text = text;
            if (error) dlg.TitleText.Foreground = (IBrush)Application.Current.FindResource("Brush.Error");
            dlg.CancelBtn.IsVisible = cancel;
            owner ??= App.ActiveWindow;
            _ = DialogHost.ShowAsync(dlg, owner, () => dlg.Ok);
        }

        public static async Task<bool> AskAsync(string text, string title, Window owner = null, string okText = "确定")
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                App.LogError("AskAsync", new InvalidOperationException("AskAsync 必须在 UI 线程调用"));
                return false;
            }
            var dlg = new MsgDialog();
            dlg.TitleText.Text = title; dlg.BodyText.Text = text;
            dlg.CancelBtn.IsVisible = true;
            dlg.OkBtn.Content = okText;
            owner ??= App.ActiveWindow;
            return await DialogHost.ShowAsync(dlg, owner, () => dlg.Ok);
        }

        void OnDrag(object s, PointerPressedEventArgs e)
        {
            if (DialogHost.InsideButton(e.Source)) return;
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (!IsVisible) return;
            if (e.Key == Key.Escape) { e.Handled = true; Ok = false; Close(); }
            else if (e.Key == Key.Enter) { e.Handled = true; Ok = true; Close(); }
        }

        void OnOk(object s, RoutedEventArgs e) { if (!IsVisible) return; Ok = true; Close(); }
        void OnCancel(object s, RoutedEventArgs e) { if (!IsVisible) return; Ok = false; Close(); }
    }
}
