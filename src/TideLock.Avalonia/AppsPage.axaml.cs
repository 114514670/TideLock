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
        bool _scanned;      // 扫描只跑一次；切回页面不再重扫、不清列表（避免"灰掉→消失→重展开"）
        bool _scanning;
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
            Loaded += (s, e) =>
            {
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TIDELOCK_TEST"))) { Dispatcher.UIThread.Post(Rebuild); return; }
                if (!_scanned) { _scanned = true; Rescan(false); }   // 首次进入扫描；此后切回来不再重扫
            };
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
            string[] picked;
            try { picked = FilePicker.PickFiles(Owner); }
            catch (Exception ex) { App.LogError("Browse", ex); MsgDialog.Show("打开文件选择框失败：" + ex.Message, error: true); return; }
            if (picked == null || picked.Length == 0) return;

            foreach (var p in picked)
            {
                try
                {
                    if (!File.Exists(p)) continue;
                    if (LockEngine.IsLocked(p))
                    {
                        MsgDialog.Show($"「{Path.GetFileName(p)}」已处于锁定状态。");
                        continue;
                    }
                    var it = _all.FirstOrDefault(a => a.ExePath.Equals(p, StringComparison.OrdinalIgnoreCase));
                    if (it == null)
                    {
                        it = new AppItem { ExePath = p, Name = Path.GetFileNameWithoutExtension(p), SourceDir = "" };
                        _all.Add(it);
                    }
                    if (!await LockFlow(it)) break;      // 取消一次即停下，避免连环弹窗
                }
                catch (Exception ex) { App.LogError("BrowseItem", ex); MsgDialog.Show("处理失败：" + ex.Message, error: true); break; }
            }
            Rebuild();
        }

        void Rescan(bool force)
        {
            if (_scanning) return;
            _scanning = true;
            // 只禁"重新扫描"按钮本身，绝不禁用整页（以前整页灰掉 = 卡死观感的根源）
            if (RescanBtn != null) RescanBtn.IsEnabled = false;
            if (_all.Count == 0) Rebuild();     // 空列表时先显示"正在扫描"，有数据则保持现状不动
            // UI 线程快照：名称以数据库为准（用户改过），避免与后台枚举竞争
            var dbEntries = _main.Db.Apps.Select(a => (a.ExePath, a.Name)).ToList();
            Task.Run(() =>
            {
                List<AppItem> list;
                try { list = AppScanner.Scan(); }
                catch (Exception ex) { App.LogError("Scan", ex); list = new List<AppItem>(); }

                foreach (var (p, n) in dbEntries)
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    bool exists = File.Exists(p) || TideVault.ExistingVault(p) != null;
                    var hit = list.FirstOrDefault(a => a.ExePath.Equals(p, StringComparison.OrdinalIgnoreCase));
                    if (hit != null)
                    {
                        if (!string.IsNullOrEmpty(n)) hit.Name = n;
                        hit.Missing = !exists;
                    }
                    else
                    {
                        list.Add(new AppItem
                        {
                            ExePath = p,
                            Name = string.IsNullOrEmpty(n) ? Path.GetFileNameWithoutExtension(p) : n,
                            SourceDir = "",
                            Missing = !exists
                        });
                    }
                }

                Dispatcher.UIThread.Post(() =>
                {
                    _all = list;
                    _scanning = false;
                    if (RescanBtn != null) RescanBtn.IsEnabled = true;
                    Rebuild();      // 新列表带逐行展开动画
                });
            });
        }

        /// <summary>切回本页时重新播放列表逐行展开（复用的是同一个页面实例）</summary>
        public void PlayEnter()
        {
            if (_all.Count > 0) Motion.Cascade(List, 28, 14, 240, 340);
        }

        bool IsLocked(string exePath) => LockEngine.IsLocked(exePath);

        void Rebuild()
        {
            List.Children.Clear();
            var kw = Search?.Text?.Trim() ?? "";
            IEnumerable<AppItem> items = _all;
            if (kw.Length > 0)
                items = items.Where(a =>
                    (a.Name?.IndexOf(kw, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                    (a.ExePath?.IndexOf(kw, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);   // 名称或路径均可搜索
            int locked = 0;
            // 已上锁的排前面，其余按名称
            var ordered = items.Select(a => (a, IsLocked(a.ExePath)))
                               .OrderByDescending(x => x.Item2)
                               .ThenBy(x => x.a.Name, StringComparer.CurrentCultureIgnoreCase);
            int idx = 0;
            bool animate = kw.Length == 0;      // 搜索时不重复动画，避免打字抖动
            foreach (var (it, l) in ordered)
            {
                if (l) locked++;
                var card = MakeCard(it, l);
                List.Children.Add(card);
                if (animate) Motion.Enter(card, Math.Min(idx * 30, 300), 14, durationMs: 240);
                idx++;
            }
            if (_scanning && _all.Count == 0)
            {
                // 扫描中：轻量加载态（小进度条），不再是"灰色禁用页 + 空白"
                var loading = new StackPanel { Spacing = 12, Margin = new Thickness(4, 28) };
                loading.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 220 });
                loading.Children.Add(new TextBlock { Text = "正在扫描已安装应用…", Classes = { "muted" } });
                List.Children.Add(loading);
            }
            else if (!_all.Any())
            {
                List.Children.Add(new TextBlock
                {
                    Text = "没有扫描到已安装应用。点「添加文件」可加密任意类型文件（生成 .TideLock）。",
                    Classes = { "muted" }, Margin = new Thickness(4, 20), TextWrapping = TextWrapping.Wrap
                });
            }
            CountText.Text = $"共 {_all.Count} 项 · 已上锁 {locked}";
        }

        Border MakeCard(AppItem item, bool locked)
        {
            // 占位图标（应用图标在后台线程提取，不卡 UI）
            var iconHost = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Background = _cSecondary, VerticalAlignment = VerticalAlignment.Center };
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
                        if (bmp != null) Dispatcher.UIThread.Post(() =>
                        {
                            captured.Icon = bmp; icon.Source = bmp; iconHost.Background = null;
                            icon.Opacity = 0;
                            Motion.Enter(icon, 0, 0, 0.9, 180);   // 图标淡入 + 轻微缩放
                        });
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
            if (item.Missing) { badge.Background = _cError; badgeText.Text = "文件缺失"; badgeText.Foreground = Brushes.White; }
            else if (locked) { badge.Background = _cSuccess; badgeText.Text = "已上锁"; badgeText.Foreground = Brushes.White; }
            else { badge.Background = _cSurfaceVariant; badgeText.Text = "未保护"; badgeText.Foreground = _cOnSurfaceVariant; }
            badge.Child = badgeText;

            var btn = new Button { Margin = new Thickness(12, 0, 0, 0) };
            if (item.Missing)
            {
                btn.Classes.Add("md3"); btn.Classes.Add("text"); btn.Content = "移除记录";
                btn.Click += async (s, e) => await RemoveEntry(item);
            }
            else if (!locked)
            {
                btn.Classes.Add("md3"); btn.Content = "设置密码上锁"; btn.Click += async (s, e) => await LockFlow(item);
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

        // ================= 上锁（任意文件：加密成 <原名>.TideLock） =================
        /// <returns>true = 继续处理下一个；false = 用户取消，停止批量</returns>
        async Task<bool> LockFlow(AppItem item)
        {
            var selfDir = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
            if (selfDir.Length > 0 && item.ExePath.StartsWith(selfDir, StringComparison.OrdinalIgnoreCase))
            {
                MsgDialog.Show("不能锁定 TideLock 自身的文件（会导致解锁窗无法启动）。", error: true);
                return true;
            }

            var dlg = new PasswordDialog(item.Name, PasswordDialog.Mode.SetLock);
            if (!await DialogHost.ShowAsync(dlg, Owner, () => dlg.Ok)) return false;

            var path = item.ExePath; var pw = dlg.Password1; var hint = dlg.Hint;
            var busy = BusyWindow.Show("正在加密 " + item.Name, Owner);
            busy.SetProgress(0);
            LockEntry entry = null;
            string err = null;
            try
            {
                await Task.Run(() =>
                {
                    string iconPath = LockEngine.IsExeKind(path) ? AppScanner.SaveIcon(path, item.Name) : null;   // 上锁前保存原图标（仅 EXE）
                    LockEngine.LockApp(path, pw, hint, (done, total) => Dispatcher.UIThread.Post(() => busy.UpdateProgress(done, total)));
                    // 指纹哈希较重，放后台算，UI 线程只做登记
                    var vault = TideVault.ExistingVault(path);
                    var st = vault != null ? Integrity.Of(vault) : null;
                    entry = new LockEntry
                    {
                        ExePath = path,
                        Name = item.Name,
                        IconPath = iconPath,
                        Hint = hint,
                        LockedAt = DateTime.Now.Ticks,
                        VaultSize = st?.Size ?? 0,
                        VaultStamp = st?.Stamp ?? 0,
                        VaultQuick = st?.Quick,
                        StubHash = LockEngine.StubHashOf(path)
                    };
                });
            }
            catch (Exception ex)
            {
                App.LogError("Lock", ex);
                err = "加密失败：" + ex.Message + (LockEngine.IsLocked(path) ? "\n检测到残留文件，请在 TideLock 中重试。" : "");
            }
            finally { busy.Finish(); }

            if (err != null) { MsgDialog.Show(err, error: true); Rebuild(); return true; }

            _main.Db.Apps.RemoveAll(a => a.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase));
            _main.Db.Apps.Add(entry);
            _main.SaveDb();
            TamperGuard.Accept(path);
            Rebuild();
            return true;
        }

        async Task RemoveEntry(AppItem item)
        {
            bool? ok = await MsgDialog.AskAsync($"「{item.Name}」的文件已不存在。\n\n只移除这条锁定记录吗？\n（如果封印文件还在，会一并保留在磁盘上不动）",
                "移除记录", Owner, "移除记录");
            if (ok != true) return;
            _main.Db.Apps.RemoveAll(a => a.ExePath.Equals(item.ExePath, StringComparison.OrdinalIgnoreCase));
            _main.SaveDb();
            _all.RemoveAll(a => a.ExePath.Equals(item.ExePath, StringComparison.OrdinalIgnoreCase));
            Rebuild();
        }

        // ================= 解锁 / 管理 =================
        async void UnlockFlow(AppItem item)
        {
            var path = item.ExePath;
            var vault = path + TideVault.VaultExt;
            if (!File.Exists(vault)) { MsgDialog.Show("封印文件不存在。"); return; }

            var dlg = new ManageDialog(item.Name, path);
            if (!await DialogHost.ShowAsync(dlg, Owner, () => dlg.Action != ManageDialog.Act.None)) return;

            try
            {
                if (dlg.Action == ManageDialog.Act.Remove)
                {
                    var busy = BusyWindow.Show("正在移除保护…", Owner);
                    string err = null;
                    try { await Task.Run(() => LockEngine.RemoveLock(path, dlg.Password, (d, t) => Dispatcher.UIThread.Post(() => busy.UpdateProgress(d, t)))); }
                    catch (System.Security.Cryptography.CryptographicException) { err = "密码不正确。"; }
                    catch (Exception ex) { App.LogError("Remove", ex); err = "失败：" + ex.Message; }
                    finally { busy.Finish(); }

                    if (err != null) { MsgDialog.Show(err, error: err != "密码不正确。"); return; }

                    var ent = _main.Db.Apps.FirstOrDefault(a => a.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase));
                    if (ent != null) { AppScanner.DeleteIcon(ent.IconPath); _main.Db.Apps.Remove(ent); }
                    _main.SaveDb();
                    Rebuild();
                }
                else if (dlg.Action == ManageDialog.Act.ChangePw)
                {
                    var np = new PasswordDialog(item.Name, PasswordDialog.Mode.ChangePw);
                    if (!await DialogHost.ShowAsync(np, Owner, () => np.Ok)) return;
                    var npw = np.Password1;
                    var nhint = np.Hint; var keepHint = string.IsNullOrEmpty(nhint) && !np.HintTouched;

                    var busy = BusyWindow.Show("正在更换密码（旧密码解封 → 新密码封印）…", Owner);
                    string err = null;
                    try { await Task.Run(() => LockEngine.ChangePassword(path, dlg.Password, npw, nhint, keepHint, (d, t) => Dispatcher.UIThread.Post(() => busy.UpdateProgress(d, t)))); }
                    catch (System.Security.Cryptography.CryptographicException) { err = "旧密码不正确。"; }
                    catch (Exception ex) { App.LogError("ChangePw", ex); err = "失败：" + ex.Message; }
                    finally { busy.Finish(); }

                    if (err != null) { MsgDialog.Show(err, error: err != "旧密码不正确。"); return; }

                    var ent = _main.Db.Apps.FirstOrDefault(a => a.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase));
                    if (ent != null && !keepHint) { ent.Hint = string.IsNullOrEmpty(nhint) ? null : nhint; _main.SaveDb(); }
                    TamperGuard.Accept(path);
                    Rebuild();
                    MsgDialog.Show("密码已更换。");
                }
                else if (dlg.Action == ManageDialog.Act.Run)
                {
                    var busy = BusyWindow.Show("解锁并运行…", Owner);
                    var pw = dlg.Password;
                    string err = null;
                    try
                    {
                        await Task.Run(() => LockEngine.GuardUnlockAndRun(path, pw,
                            s => Dispatcher.UIThread.Post(() =>
                            {
                                if (s.Contains("正在打开") || s.Contains("正在启动")) busy.Finish();   // 已打开，不必一直占着"请稍候"
                                else busy.UpdateStatus(s);
                            }),
                            (done, total) => Dispatcher.UIThread.Post(() => busy.UpdateProgress(done, total))));
                        TamperGuard.Accept(path);      // 自动重封后的新指纹由标记传递，避免误报篡改
                    }
                    catch (System.Security.Cryptography.CryptographicException) { err = "密码不正确。"; }
                    catch (Exception ex) { App.LogError("Run", ex); err = "失败：" + ex.Message; }
                    finally { busy.Finish(); }
                    Rebuild();
                    if (err != null) MsgDialog.Show(err, error: err != "密码不正确。");
                }
            }
            catch (Exception ex)
            {
                App.LogError("UnlockFlow", ex);
                MsgDialog.Show("操作失败：" + ex.Message, error: true);
            }
        }
    }
}
