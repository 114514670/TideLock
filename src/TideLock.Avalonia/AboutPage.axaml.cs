using System.Diagnostics;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace TideLock
{
    public partial class AboutPage : UserControl
    {
        static readonly Transitions Fade = new Transitions
        {
            new DoubleTransition { Property = OpacityProperty, Duration = System.TimeSpan.FromMilliseconds(220) }
        };

        public AboutPage()
        {
            InitializeComponent();
            VersionText.Text = $"潮汐应用锁 · v{App.Version}（任意文件 · 无大小限制）";
            Glow.Transitions = Fade;
            Loaded += (_, _) => Motion.Cascade(RootPanel);   // 每次进入"关于"：区块自上而下展开
        }

        void OnBrandEnter(object s, Avalonia.Input.PointerEventArgs e) => Glow.Opacity = 1;   // 光感
        void OnBrandLeave(object s, Avalonia.Input.PointerEventArgs e) => Glow.Opacity = 0;

        void OnBrandClick(object s, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://github.com/114514670/TideLock")
                { UseShellExecute = true });
            }
            catch (System.Exception ex)
            {
                App.LogError("OpenGitHub", ex);
                MsgDialog.Show("无法打开浏览器，请手动访问：\ngithub.com/114514670/TideLock", error: true);
            }
        }
    }
}
