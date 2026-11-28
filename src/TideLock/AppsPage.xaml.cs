using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TideLock
{
    public partial class AppsPage : Page
    {
        readonly MainWindow _main;
        List<AppItem> _all = new List<AppItem>();

        public AppsPage(MainWindow main)
        {
            InitializeComponent();
            _main = main;
            Loaded += (s, e) => Rescan(false);
        }

        void OnSearch(object s, TextChangedEventArgs e) => Rebuild();

        void OnRescan(object s, RoutedEventArgs e) => Rescan(true);

        void OnBrowse(object s, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择要上锁的 EXE",
                Filter = "程序 (*.exe)|*.exe",
                CheckFileExists = true
            };
            if (dlg.ShowDialog() == true)
            {
                var path = dlg.FileName;
                if (!_all.Any(a => a.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase)))
                {
                    _all.Add(new AppItem { ExePath = path, Name = Path.GetFileNameWithoutExtension(path), SourceDir = "" });
                }
                Rebuild();
            }
        }

        void Rescan(bool force)
        {
            RescanBtn.IsEnabled = false;
            Task.Run(() =>
            {
                var list = AppScanner.Scan();
                // 合并库里已知条目（可能不在扫描域内）
                var known = _main.Db.Apps.Select(a => a.ExePath).ToList();
                foreach (var k in known)
                {
                    if (File.Exists(k) && !list.Any(a => a.ExePath.Equals(k, StringComparison.OrdinalIgnoreCase)))
                        list.Add(new AppItem { ExePath = k, Name = Path.GetFileNameWithoutExtension(k), SourceDir = "" });
                }
                Dispatcher.Invoke(() =>
                {
                    _all = list;
                    Rebuild();
                    RescanBtn.IsEnabled = true;
                });
            });
        }

        bool IsLocked(string exePath) => File.Exists(exePath + TideVault.VaultExt);

        void Rebuild()
        {
            List.Children.Clear();
            var kw = Search.Text?.Trim() ?? "";
            IEnumerable<AppItem> items = _all;
            if (kw.Length > 0)
                items = items.Where(a => a.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0);

            int locked = 0;
            foreach (var it in items)
            {
                var isLocked = IsLocked(it.ExePath);
                if (isLocked) locked++;
                List.Children.Add(MakeCard(it, isLocked));
            }

            // 库里有但扫描域没有的失效条目提醒
            CountText.Text = $"共 {_all.Count} 个应用 · 已上锁 {locked}";
        }

        Border MakeCard(AppItem item, bool isLocked)
        {
            Image icon = null;
            try
            {
                var ic = AppScanner.GetIcon(item.ExePath, 48);
                if (ic != null)
                {
                    icon = new Image { Source = ic, Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center };
                }
            }
            catch { }

            var name = new TextBlock
            {
                Text = item.Name,
                FontSize = 14, FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Brush.Text")
            };
            var path = new TextBlock
            {
                Text = item.ExePath,
                FontSize = 11,
                Foreground = (Brush)FindResource("Brush.Text2"),
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var badge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 3, 9, 3)
            };
            var badgeText = new TextBlock { FontSize = 11 };
            if (isLocked)
            {
                badge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2E3D33"));
                badgeText.Text = "🔒 已上锁"; badgeText.Foreground = (Brush)FindResource("Brush.Ok");
            }
            else
            {
                badge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3A3A41"));
                badgeText.Text = "未保护"; badgeText.Foreground = (Brush)FindResource("Brush.Text2");
            }
            badge.Child = badgeText;

            var btn = new Button();
            if (!isLocked)
            {
                btn.Style = (Style)FindResource("Btn.Accent");
                btn.Content = "🔒 设置密码上锁";
                btn.Click += (s, e) => LockFlow(item);
            }
            else
            {
                btn.Style = (Style)FindResource("Btn.Card");
                btn.Content = "🔓 解锁 / 管理";
                btn.Click += (s, e) => UnlockFlow(item);
            }

            var head = new StackPanel { Orientation = Orientation.Horizontal };
            if (icon != null) head.Children.Add(icon);
            var txt = new StackPanel { Margin = new Thickness(icon != null ? 12 : 0, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            txt.Children.Add(name); txt.Children.Add(path);
            head.Children.Add(txt);

            var card = new Border
            {
                Style = (Style)FindResource("AppCard")
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(head, 0); Grid.SetColumn(badge, 1); Grid.SetColumn(btn, 2);
            badge.Margin = new Thickness(0, 0, 12, 0);
            grid.Children.Add(head); grid.Children.Add(badge); grid.Children.Add(btn);
            card.Child = grid;
            return card;
        }

        // ================= 上锁流程 =================
        void LockFlow(AppItem item)
        {
            if (!LockEngine.IsPEFile(item.ExePath))
            {
                MessageBox.Show("不是有效的 EXE 文件。", "TideLock"); return;
            }

            var dlg = new PasswordDialog(item.Name, PasswordDialog.Mode.SetLock);
            if (dlg.ShowDialog() != true) return;

            var pw = dlg.Password1;
            var hint = dlg.Hint;
            var path = item.ExePath;

            var busy = new BusyWindow("正在封印 " + item.Name + " …\n潮汐密钥派生（PBKDF2 600,000 轮）+ 双重 AES-256-GCM");
            Task.Run(() =>
            {
                try
                {
                    LockEngine.LockApp(path, pw);
                    _main.Db.Apps.Add(new LockEntry
                    {
                        ExePath = path,
                        Name = item.Name,
                        IconPath = hint,
                        LockedAt = DateTime.Now.Ticks
                    });
                    _main.SaveDb();
                    Dispatcher.Invoke(() => { busy.Close(); Rebuild(); });
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() =>
                    {
                        busy.Close();
                        MessageBox.Show("上锁失败：" + ex.Message, "TideLock", MessageBoxButton.OK, MessageBoxImage.Error);
                    });
                }
            });
            busy.ShowDialog();
        }

        // ================= 解锁 / 管理流程 =================
        void UnlockFlow(AppItem item)
        {
            var path = item.ExePath;
            var vault = path + TideVault.VaultExt;
            if (!File.Exists(vault))
            {
                MessageBox.Show("封印文件不存在。", "TideLock"); return;
            }

            var dlg = new ManageDialog(item.Name, path);
            dlg.Owner = Window.GetWindow(this);
            if (dlg.ShowDialog() == true)
            {
                if (dlg.Action == ManageDialog.Act.Remove)
                {
                    var busy = new BusyWindow("正在移除保护…");
                    Task.Run(() =>
                    {
                        try
                        {
                            LockEngine.RemoveLock(path, dlg.Password);
                            _main.Db.Apps.RemoveAll(a => a.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase));
                            _main.SaveDb();
                            Dispatcher.Invoke(() => { busy.Close(); Rebuild(); });
                        }
                        catch (System.Security.Cryptography.CryptographicException)
                        {
                            Dispatcher.Invoke(() => { busy.Close(); MessageBox.Show("密码不正确。", "TideLock"); });
                        }
                        catch (Exception ex)
                        {
                            Dispatcher.Invoke(() => { busy.Close(); MessageBox.Show("失败：" + ex.Message, "TideLock"); });
                        }
                    });
                    busy.ShowDialog();
                }
                else if (dlg.Action == ManageDialog.Act.ChangePw)
                {
                    var npw = NewPasswordForChange(dlg.Password);
                    if (npw == null) return;
                    var busy = new BusyWindow("正在重封印（旧密码解封 → 新密码封印）…");
                    Task.Run(() =>
                    {
                        try
                        {
                            var oldKeys = TideCore.LockKeys(dlg.Password);
                            var info = TideVault.OpenVault(oldKeys, File.ReadAllBytes(vault));
                            var iv1 = System.Security.Cryptography.RandomNumberGenerator.GetBytes(12);
                            var iv2 = System.Security.Cryptography.RandomNumberGenerator.GetBytes(12);
                            var newVault = TideVault.BuildVault(TideCore.LockKeys(npw), info.PlainBytes, Path.GetFileName(path), iv1, iv2);
                            File.WriteAllBytes(vault, newVault);
                            Dispatcher.Invoke(() => { busy.Close(); MessageBox.Show("密码已更换。", "TideLock"); });
                        }
                        catch (System.Security.Cryptography.CryptographicException)
                        {
                            Dispatcher.Invoke(() => { busy.Close(); MessageBox.Show("旧密码不正确。", "TideLock"); });
                        }
                        catch (Exception ex)
                        {
                            Dispatcher.Invoke(() => { busy.Close(); MessageBox.Show("失败：" + ex.Message, "TideLock"); });
                        }
                    });
                    busy.ShowDialog();
                }
                // Act.RunOnce → 已验证密码，直接走解锁运行流程
                else if (dlg.Action == ManageDialog.Act.Run)
                {
                    var busy = new BusyWindow("解锁并运行…");
                    var pw = dlg.Password;
                    var path2 = path;
                    Task.Run(() =>
                    {
                        try
                        {
                            LockEngine.GuardUnlockAndRun(path2, pw, s => Dispatcher.Invoke(() => busy.UpdateStatus(s)));
                            Dispatcher.Invoke(() => { busy.Close(); Rebuild(); });
                        }
                        catch (System.Security.Cryptography.CryptographicException)
                        {
                            Dispatcher.Invoke(() => { busy.Close(); MessageBox.Show("密码不正确。", "TideLock"); });
                        }
                        catch (Exception ex)
                        {
                            Dispatcher.Invoke(() => { busy.Close(); MessageBox.Show("失败：" + ex.Message, "TideLock", MessageBoxButton.OK, MessageBoxImage.Error); });
                        }
                    });
                    busy.Owner = Window.GetWindow(this);
                    busy.ShowDialog();
                    Rebuild();
                }
            }
        }

        string NewPasswordForChange(string oldPw)
        {
            var d = new PasswordDialog(itemName: "更换应用密码", PasswordDialog.Mode.ChangePw);
            if (d.ShowDialog() == true) return d.Password1;
            return null;
        }
    }
}
