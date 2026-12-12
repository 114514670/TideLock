using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TideLock
{
    public partial class AppsPage : UserControl
    {
        readonly MainWindow _main;
        List<AppItem> _all = new List<AppItem>();
        readonly SolidColorBrush _cPrimary, _cOnPrimary, _cSecondary, _cOnSecondary,
            _cOnSurface, _cOnSurfaceVariant, _cOutlineVariant, _cSurfaceVariant, _cSuccess, _cError;

        public AppsPage(MainWindow main)
        {
            InitializeComponent();
            _main = main;
            _cPrimary = Res("Brush.Primary"); _cOnPrimary = Res("Brush.OnPrimary");
            _cSecondary = Res("Brush.SecondaryContainer"); _cOnSecondary = Res("Brush.OnSecondaryContainer");
            _cOnSurface = Res("Brush.OnSurface"); _cOnSurfaceVariant = Res("Brush.OnSurfaceVariant");
            _cOutlineVariant = Res("Brush.OutlineVariant"); _cSurfaceVariant = Res("Brush.SurfaceVariant");
            _cSuccess = Res("Brush.Success"); _cError = Res("Brush.Error");
            Loaded += (s, e) => { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TIDELOCK_TEST"))) Rescan(false); else Dispatcher.UIThread.Post(Rebuild); };
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TIDELOCK_TEST")))
            {
                _all = new List<AppItem> {
                    new AppItem { Name = "微信", ExePath = @"C:\Program Files\Tencent\WeChat\WeChat.exe" },
                    new AppItem { Name = "Steam", ExePath = @"D:\Steam\steam.exe" },
                    new AppItem { Name = "Chrome", ExePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe" },
                };
            }
        }

        SolidColorBrush Res(string key) => (SolidColorBrush)Avalonia.Application.Current.FindResource(key);

        void OnSearch(object s, TextChangedEventArgs e) => Rebuild();
        void OnRescan(object s, RoutedEventArgs e) => Rescan(true);

        async void OnBrowse(object s, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window;
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择要上锁的文件",
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("程序") { Patterns = new[] { "*.exe" } },
                    new FilePickerFileType("所有文件") { Patterns = new[] { "*" } }
                }
            });
            if (files == null || files.Count == 0) return;
            foreach (var f in files)
            {
                var path = f.TryGetLocalPath() ?? f.Path.ToString();
                if (!_all.Any(a => a.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase)))
                    _all.Add(new AppItem { ExePath = path, Name = Path.GetFileNameWithoutExtension(path), SourceDir = "" });
            }
            Rebuild();
        }

        void Rescan(bool force)
        {
            IsEnabled = false;
            var dbPaths = _main.Db.Apps.Select(a => a.ExePath).ToList();   // UI 线程快照，避免与后台枚举竞争
            Task.Run(() =>
            {
                var list = AppScanner.Scan();
                foreach (var k in dbPaths)
                    if (File.Exists(k) && !list.Any(a => a.ExePath.Equals(k, StringComparison.OrdinalIgnoreCase)))
                        list.Add(new AppItem { ExePath = k, Name = Path.GetFileNameWithoutExtension(k), SourceDir = "" });
                Dispatcher.UIThread.Post(() => { _all = list; Rebuild(); IsEnabled = true; });
            });
        }

        bool IsLocked(string exePath) => File.Exists(exePath + TideVault.VaultExt);

        void Rebuild()
        {
            List.Children.Clear();
            var kw = Search?.Text?.Trim() ?? "";
            IEnumerable<AppItem> items = _all;
            if (kw.Length > 0) items = items.Where(a => a.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0);
            int locked = 0;
            // 已上锁的排前面，其余按名称
            var ordered = items.Select(a => (a, IsLocked(a.ExePath)))
                               .OrderByDescending(x => x.Item2)
                               .ThenBy(x => x.a.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var (it, l) in ordered)
            {
                if (l) locked++;
                List.Children.Add(MakeCard(it, l));
            }
            if (!_all.Any())
                List.Children.Add(new TextBlock
                {
                    Text = "没有扫描到应用。点「添加 EXE」手动选择任意程序。",
                    Classes = { "muted" }, Margin = new Thickness(4, 20)
                });
            CountText.Text = $"共 {_all.Count} 个应用 · 已上锁 {locked}";
        }

        Border MakeCard(AppItem item, bool locked)
        {
            // 占位图标（应用图标在后台线程提取，不卡 UI）
            var iconHost = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Background = _cSecondary, VerticalAlignment = VerticalAlignment.Center };
            Image icon = null;
            if (LockEngine.IsExeKind(item.ExePath))
            {
                icon = new Image { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center };
                iconHost.Child = icon;
            }
            else
            {
                // 非 EXE：文档字形（Material Icons description）
                var glyph = new Avalonia.Controls.Shapes.Path
                {
                    Fill = _cPrimary, Width = 22, Height = 22, Stretch = Avalonia.Media.Stretch.Uniform,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Data = Avalonia.Media.Geometry.Parse("M14,2H6C4.9,2,4.01,2.9,4.01,4L4,20c0,1.1,0.89,2,1.99,2H18c1.1,0,2-0.9,2-2V8L14,2z M16,18H8v-2h8V18z M16,14H8v-2h8V14z M13,9V3.5L18.5,9H13z")
                };
                iconHost.Child = glyph;
            }
            var captured = item;
            if (icon != null)
            {
                if (captured.Icon != null) { icon.Source = captured.Icon; iconHost.Background = null; }
                else
                {
                    _ = Task.Run(() =>
                    {
                        // 已上锁：原位是看门程序，用上锁时保存的原图标；否则从 EXE 提取
                        var saved = locked ? _main.Db.Apps.FirstOrDefault(a => a.ExePath.Equals(captured.ExePath, StringComparison.OrdinalIgnoreCase))?.IconPath : null;
                        var bmp = AppScanner.LoadIcon(saved) ?? AppScanner.GetIcon(captured.ExePath, 48);
                        if (bmp != null) Dispatcher.UIThread.Post(() => { captured.Icon = bmp; icon.Source = bmp; iconHost.Background = null; });
                    });
                }
            }

            var name = new TextBlock { Text = item.Name, Classes = { "title" } };
            var path = new TextBlock
            {
                Text = item.ExePath, Classes = { "muted" }, FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var txt = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 12, 0) };
            txt.Children.Add(name); txt.Children.Add(path);

            var badge = new Border { Classes = { "badge" } };
            var badgeText = new TextBlock { FontSize = 12, FontWeight = FontWeight.Medium };
            if (locked) { badge.Background = _cSuccess; badgeText.Text = "已上锁"; badgeText.Foreground = Brushes.White; }
            else { badge.Background = _cSurfaceVariant; badgeText.Text = "未保护"; badgeText.Foreground = _cOnSurfaceVariant; }
            badge.Child = badgeText;

            var btn = new Button { Margin = new Thickness(12, 0, 0, 0) };
            if (!locked)
            {
                btn.Classes.Add("md3"); btn.Content = "设置密码上锁"; btn.Click += (s, e) => LockFlow(item);
            }
            else
            {
                btn.Classes.Add("md3"); btn.Classes.Add("tonal"); btn.Content = "解锁 / 管理"; btn.Click += (s, e) => UnlockFlow(item);
            }

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
            Grid.SetColumn(iconHost, 0); Grid.SetColumn(txt, 1); Grid.SetColumn(badge, 2); Grid.SetColumn(btn, 3);
            grid.Children.Add(iconHost); grid.Children.Add(txt); grid.Children.Add(badge); grid.Children.Add(btn);

            return new Border { Classes = { "card" }, Child = grid };
        }

        Window Owner => TopLevel.GetTopLevel(this) as Window ?? App.ActiveWindow;

        // ================= 上锁 =================
        async void LockFlow(AppItem item)
        {
            var selfDir = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
            if (selfDir.Length > 0 && item.ExePath.StartsWith(selfDir, StringComparison.OrdinalIgnoreCase))
            { MsgDialog.Show("不能锁定 TideLock 自身的文件（会导致解锁窗无法启动）。", error: true); return; }
            if (!LockEngine.IsPEFile(item.ExePath)) { MsgDialog.Show("不是有效的 EXE 文件。", error: true); return; }
            var dlg = new PasswordDialog(item.Name, PasswordDialog.Mode.SetLock);
            if (await dlg.ShowDialog<bool?>(Owner) != true) return;

            var path = item.ExePath; var pw = dlg.Password1; var hint = dlg.Hint;
            var busy = BusyWindow.Show("正在封印 " + item.Name + " …", Owner);
            string iconPath = null;
            try
            {
                await Task.Run(() =>
                {
                    iconPath = LockEngine.IsExeKind(path) ? AppScanner.SaveIcon(item.ExePath, item.Name) : null;   // 上锁前保存原图标（仅 EXE）
                    LockEngine.LockApp(path, pw, hint, (done, total) => Dispatcher.UIThread.Post(() => busy.UpdateProgress(done, total)));
                });
            }
            catch (Exception ex)
            {
                busy.Close();
                MsgDialog.Show("上锁失败：" + ex.Message + (File.Exists(path + ".tidevault") && File.Exists(path + ".tidepending") ? "\n检测到残留文件，请在 TideLock 中重试。" : ""), error: true);
                App.LogError("Lock", ex);
                Rebuild();
                return;
            }
            // 库的修改与保存必须在 UI 线程（其他页面可能在枚历 Apps）
            _main.Db.Apps.RemoveAll(a => a.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase));
            _main.Db.Apps.Add(new LockEntry { ExePath = path, Name = item.Name, IconPath = iconPath, Hint = hint, LockedAt = DateTime.Now.Ticks });
            _main.SaveDb();
            busy.Close();
            Rebuild();
        }

        // ================= 解锁 / 管理 =================
        async void UnlockFlow(AppItem item)
        {
            var path = item.ExePath;
            var vault = path + TideVault.VaultExt;
            if (!File.Exists(vault)) { MsgDialog.Show("封印文件不存在。"); return; }

            var dlg = new ManageDialog(item.Name, path);
            if (await dlg.ShowDialog<bool?>(Owner) != true) return;

            if (dlg.Action == ManageDialog.Act.Remove)
            {
                var busy = BusyWindow.Show("正在移除保护…", Owner);
                await Task.Run(() =>
                {
                    try
                    {
                        LockEngine.RemoveLock(path, dlg.Password);
                        Dispatcher.UIThread.Post(() =>
                        {
                            var ent = _main.Db.Apps.FirstOrDefault(a => a.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase));
                            if (ent != null) { AppScanner.DeleteIcon(ent.IconPath); _main.Db.Apps.Remove(ent); }
                            _main.SaveDb();
                            busy.Close(); Rebuild();
                        });
                    }
                    catch (System.Security.Cryptography.CryptographicException)
                    { Dispatcher.UIThread.Post(() => { busy.Close(); MsgDialog.Show("密码不正确。"); }); }
                    catch (Exception ex)
                    { Dispatcher.UIThread.Post(() => { busy.Close(); MsgDialog.Show("失败：" + ex.Message, error: true); }); }
                });
            }
            else if (dlg.Action == ManageDialog.Act.ChangePw)
            {
                var np = new PasswordDialog(item.Name, PasswordDialog.Mode.ChangePw);
                if (await np.ShowDialog<bool?>(Owner) != true) return;
                var busy = BusyWindow.Show("正在更换密码（旧密码解封 → 新密码封印）…", Owner);
                var npw = np.Password1;
                var nhint = np.Hint; var keepHint = string.IsNullOrEmpty(nhint) && !np.HintTouched;
                await Task.Run(() =>
                {
                    try
                    {
                        LockEngine.ChangePassword(path, dlg.Password, npw, nhint, keepHint);
                        Dispatcher.UIThread.Post(() =>
                        {
                            var ent = _main.Db.Apps.FirstOrDefault(a => a.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase));
                            if (ent != null && !keepHint) { ent.Hint = string.IsNullOrEmpty(nhint) ? null : nhint; _main.SaveDb(); }
                            busy.Close(); MsgDialog.Show("密码已更换。");
                        });
                    }
                    catch (System.Security.Cryptography.CryptographicException)
                    { Dispatcher.UIThread.Post(() => { busy.Close(); MsgDialog.Show("旧密码不正确。"); }); }
                    catch (Exception ex)
                    { Dispatcher.UIThread.Post(() => { busy.Close(); MsgDialog.Show("失败：" + ex.Message, error: true); }); }
                });
            }
            else if (dlg.Action == ManageDialog.Act.Run)
            {
                var busy = BusyWindow.Show("解锁并运行…", Owner);
                var pw = dlg.Password;
                await Task.Run(() =>
                {
                    try
                    {
                        LockEngine.GuardUnlockAndRun(path, pw,
                            s => Dispatcher.UIThread.Post(() =>
                            {
                                if (s.Contains("正在打开") || s.Contains("正在启动")) { busy.Close(); }   // 已打开，不必一直占着"请稍候"
                                else busy.UpdateStatus(s);
                            }),
                            (done, total) => Dispatcher.UIThread.Post(() => busy.UpdateProgress(done, total)));
                        Dispatcher.UIThread.Post(() => { busy.Close(); Rebuild(); });
                    }
                    catch (System.Security.Cryptography.CryptographicException)
                    { Dispatcher.UIThread.Post(() => { busy.Close(); MsgDialog.Show("密码不正确。"); }); }
                    catch (Exception ex)
                    { Dispatcher.UIThread.Post(() => { busy.Close(); MsgDialog.Show("失败：" + ex.Message, error: true); }); }
                });
            }
        }
    }
}
