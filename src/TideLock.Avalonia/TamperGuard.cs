// ============================================================
//  TamperGuard —— 封印/看门篡改检测
//  每 4 秒比对一次指纹（长度 + 首尾块哈希）：
//   · TideLock 自己重封 → .tls 标记认账，静默更新基线
//   · 外部改动 → 弹密码框确认；密码正确则恢复看门、刷新指纹
//  本地信任模型：能改文件的人也能删程序，这里防的是误改/误替换/半途中断。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;

namespace TideLock
{
    public static class TamperGuard
    {
        sealed class Issue
        {
            public LockEntry Entry;
            public VaultStamp Stamp;
            public string Vault;
            public bool StubBad;
            public bool VaultMissing;
        }

        // 后台检查只"收集"基线更新，不直接改 LockEntry（跨线程改对象会与 UI 的保存竞争）。
        // 回到 UI 线程后再按 ExePath 匹配应用。
        sealed class BaselineUpdate
        {
            public string ExePath;
            public long Size;
            public long Stamp;
            public string Quick;
            public string StubHash;
        }

        static App _app;
        static LockDb _db;
        static DispatcherTimer _timer;
        static bool _busy, _asking;
        static readonly HashSet<string> _acked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static void Start(App app, LockDb db, string master)
        {
            Stop();
            _app = app; _db = db;
            if (!OperatingSystem.IsWindows() || db == null) return;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
            Tick();
        }

        public static void Stop()
        {
            try { _timer?.Stop(); } catch { }
            _timer = null;
            _acked.Clear();
            _busy = _asking = false;
        }

        /// <summary>TideLock 内部刚重封过：下次检查直接认账（标记文件也由 LockEngine 写入）</summary>
        public static void Accept(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            var vault = TideVault.ExistingVault(path);
            if (vault == null) return;
            Integrity.WriteMarker(vault);
            _acked.Remove(path);
        }

        static void Tick()
        {
            if (_busy || _asking || _db == null) return;
            var entries = _db.Apps.ToList();
            if (entries.Count == 0) return;

            _busy = true;
            Task.Run(() =>
            {
                var issues = new List<Issue>();
                var updates = new List<BaselineUpdate>();
                var acceptedPaths = new List<string>();
                foreach (var e in entries)
                {
                    try
                    {
                        if (string.IsNullOrEmpty(e.ExePath)) continue;
                        // 解锁运行中：封印本来就会被重写，跳过
                        if (File.Exists(e.ExePath + LockEngine.PendingExt)) continue;

                        var vault = TideVault.ExistingVault(e.ExePath);
                        if (vault == null)
                        {
                            if (e.VaultQuick != null) issues.Add(new Issue { Entry = e, VaultMissing = true });
                            continue;
                        }
                        var st = Integrity.Of(vault);
                        if (st == null) continue;

                        var sh = LockEngine.StubHashOf(e.ExePath) ?? e.StubHash;

                        // TideLock 自己刚重封 / 首次运行（升级上来的老记录）：建立基线
                        if (Integrity.ConsumeMarker(vault, st) || string.IsNullOrEmpty(e.VaultQuick))
                        {
                            updates.Add(new BaselineUpdate { ExePath = e.ExePath, Size = st.Size, Stamp = st.Stamp, Quick = st.Quick, StubHash = sh });
                            acceptedPaths.Add(e.ExePath);
                            continue;
                        }

                        bool vaultChanged = st.Size != e.VaultSize || st.Quick != e.VaultQuick;
                        bool stubBad = false;
                        if (LockEngine.IsExeKind(e.ExePath) && !string.IsNullOrEmpty(e.StubHash))
                            stubBad = sh == null || !sh.Equals(e.StubHash, StringComparison.OrdinalIgnoreCase);

                        if (vaultChanged || stubBad)
                            issues.Add(new Issue { Entry = e, Stamp = st, Vault = vault, StubBad = stubBad });
                        else if (st.Stamp != e.VaultStamp)
                            updates.Add(new BaselineUpdate { ExePath = e.ExePath, Size = e.VaultSize, Stamp = st.Stamp, Quick = e.VaultQuick, StubHash = sh });
                    }
                    catch { }
                }

                Dispatcher.UIThread.Post(() =>
                {
                    _busy = false;
                    bool dirty = false;
                    // 在 UI 线程应用更新，且只更新仍在数据库中的条目（用户可能刚移除）
                    if (_db != null)
                    {
                        foreach (var u in updates)
                        {
                            var e = _db.Apps.FirstOrDefault(a => string.Equals(a.ExePath, u.ExePath, StringComparison.OrdinalIgnoreCase));
                            if (e == null) continue;
                            e.VaultSize = u.Size; e.VaultStamp = u.Stamp; e.VaultQuick = u.Quick; e.StubHash = u.StubHash;
                            dirty = true;
                        }
                        foreach (var p in acceptedPaths) _acked.Remove(p);
                    }
                    if (dirty) { try { App.MainWin?.SaveDb(); } catch { } }
                    if (issues.Count > 0) _ = HandleIssues(issues);
                });
            });
        }

        static async Task HandleIssues(List<Issue> issues)
        {
            if (_asking) return;
            _asking = true;
            try
            {
                var it = issues.FirstOrDefault(i => !_acked.Contains(i.Entry.ExePath));
                if (it == null) return;
                _acked.Add(it.Entry.ExePath);

                var name = string.IsNullOrEmpty(it.Entry.Name)
                    ? Path.GetFileNameWithoutExtension(it.Entry.ExePath)
                    : it.Entry.Name;

                if (it.VaultMissing)
                {
                    // 原文件仍在且不是看门 → 上次退出时没能自动重封（例如托盘/启动器类应用），不是数据丢失
                    bool originalAlive = File.Exists(it.Entry.ExePath) && !LockEngine.IsStubAt(it.Entry.ExePath);
                    if (originalAlive)
                    {
                        MsgDialog.Show($"「{name}」上次退出时未能自动重新封印，目前处于解锁状态。\n\n" +
                                       "原文件完好，没有丢失；可在 TideLock 中重新设置密码上锁，恢复保护。",
                                       "需要重新上锁");
                        return;
                    }

                    MsgDialog.Show($"「{name}」的封印文件已丢失。\n\n" +
                                   $"位置：{it.Entry.ExePath}{TideVault.VaultExt}\n" +
                                   "如果不是你手动删除的，请立刻检查磁盘/杀毒软件隔离区。\n" +
                                   "封印丢失后无法再解锁，但剩余记录会保留。", "封印丢失", error: true);
                    return;
                }

                var tip = it.StubBad
                    ? "检测到该应用的看门程序被替换或修改。\n输入应用密码确认后，会自动恢复看门程序并重新记录指纹。"
                    : "检测到该应用的封印文件被修改。\n输入应用密码确认后，会重新记录指纹。";

                var dlg = new PasswordDialog(name, PasswordDialog.Mode.Verify, tip);
                var owner = App.ActiveWindow ?? App.MainWin;
                var ok = await ShowVerify(dlg, owner);
                if (ok != true)
                {
                    MsgDialog.Show($"未确认「{name}」的修改。保护状态保持不变，下次启动时会再次提示。");
                    return;
                }

                var pw = dlg.Password1;
                var vault = it.Vault;
                bool good = await Task.Run(() => TideVault.TryVerifyFile(TideCore.LockKeys(pw), vault));
                if (!good)
                {
                    MsgDialog.Show("密码不正确，无法确认该修改。", error: true);
                    return;
                }

                bool restored = false;
                if (it.StubBad) restored = LockEngine.RestoreStub(it.Entry.ExePath);

                var now = Integrity.Of(vault);
                if (now != null)
                {
                    it.Entry.VaultSize = now.Size; it.Entry.VaultStamp = now.Stamp; it.Entry.VaultQuick = now.Quick;
                }
                it.Entry.StubHash = LockEngine.StubHashOf(it.Entry.ExePath) ?? it.Entry.StubHash;

                // 未上锁的普通文件：若原位突然出现同名文件，属于异常，提示用户
                try { App.MainWin?.SaveDb(); } catch { }

                MsgDialog.Show($"已确认「{name}」的修改，指纹已更新。" +
                               (restored ? "\n看门程序已按模板恢复。" : ""));
            }
            catch (Exception ex)
            {
                App.LogError("Tamper", ex);
            }
            finally { _asking = false; }
        }

        static Task<bool> ShowVerify(PasswordDialog dlg, Window owner)
        {
            // 统一走 DialogHost：置顶、非阻塞、异常也能恢复 owner，绝不把界面卡在禁用态
            return DialogHost.ShowAsync(dlg, owner, () => dlg.Ok);
        }
    }
}
