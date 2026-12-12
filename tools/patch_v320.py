#!/usr/bin/env python3
"""v3.2.0 补丁：基于 v3.1.1 干净源码应用。每处替换都校验原文存在，防止误改。"""
import re, os, sys
os.chdir('/home/z/my-project/applock/src/TideLock.Avalonia')

def sub(path, pairs):
    s = open(path).read()
    for a, b in pairs:
        if a not in s:
            print("!! MISSING", path, repr(a[:70]))
            sys.exit(1)
        s = s.replace(a, b)
    open(path, 'w').write(s)

# A. 主密码修改后同步主窗口
sub('MainWindow.axaml.cs', [('        internal readonly string MasterPassword;', '        internal string MasterPassword;')])
sub('ChangeMasterDialog.axaml.cs', [
    ('            App.MasterPassword = p1;',
     '            App.MasterPassword = p1;\n            _main.MasterPassword = p1;      // 主窗口同步，否则后续保存会用旧密码重新封印'),
])

# B. 解锁窗暴力尝试限速 + 运行计数
sub('GuardWindow.axaml.cs', [
    ('        bool _busy = false;\n        public bool Invalid;',
     '        bool _busy = false;\n        int _fails = 0;                 // 连续失败次数 → 递增等待，拖慢暴力尝试\n        public bool Invalid;'),
    ('            if (_pw.Length < 4) { SetStatus("密码至少 4 位", error: true); return; }\n            _busy = true;\n            SetStatus("潮汐密钥派生中…");',
     '            if (_pw.Length < 4) { SetStatus("密码至少 4 位", error: true); return; }\n            _busy = true;\n'
     '            if (_fails >= 5)\n'
     '            {\n'
     '                int wait = _fails >= 15 ? 15000 : _fails >= 10 ? 6000 : 2500;\n'
     '                SetStatus("尝试次数过多，请稍候…");\n'
     '                Task.Delay(wait).ContinueWith(_ => Dispatcher.UIThread.Post(() => { _busy = false; TryUnlock(); }));\n'
     '                return;\n'
     '            }\n'
     '            SetStatus("潮汐密钥派生中…");'),
    ('                try\n                {\n                    // 统一走 LockEngine',
     '                try\n                {\n                    App.RunningGuards++;\n                    // 统一走 LockEngine'),
    ('                    Dispatcher.UIThread.Post(Close);\n                }\n                catch (CryptographicException) { Fail("PASSWORD_WRONG"); }\n                catch (Exception ex) { Fail("解锁失败：" + ex.Message); }',
     '                    Dispatcher.UIThread.Post(Close);\n                }\n'
     '                catch (CryptographicException) { Fail("PASSWORD_WRONG"); }\n'
     '                catch (Exception ex) { Fail("解锁失败：" + ex.Message); }\n'
     '                finally { App.RunningGuards--; }'),
    ('            if (msg == "PASSWORD_WRONG")\n            {\n                SetStatus("密码不正确", error: true);',
     '            if (msg == "PASSWORD_WRONG")\n            {\n                _fails++;\n'
     '                SetStatus(_fails >= 5 ? $"密码不正确（已失败 {_fails} 次，再次尝试需等待）" : "密码不正确", error: true);'),
])

# C. 解锁运行计数（LockEngine 内部精确计数）
sub('LockEngine.cs', [
    ('            status?.Invoke("已解锁，正在启动…");',
     '            App.RunningGuards++;\n            status?.Invoke("已解锁，正在启动…");'),
])
s = open('LockEngine.cs').read()
start = s.index('            App.RunningGuards++;\n            status?.Invoke("已解锁，正在启动…");')
end = s.index('        static void TryRestoreStub(')
inner = s[start:end]
open_tag = '            App.RunningGuards++;\n            status?.Invoke("已解锁，正在启动…");'
rest = inner[len(open_tag):]
new = ('            status?.Invoke("已解锁，正在启动…");\n'
       '            App.RunningGuards++;\n'
       '            try\n'
       '            {\n'
       + rest.rstrip().rstrip('}').rstrip()
       + '\n            }\n'
       '            finally { App.RunningGuards--; }\n'
       '        }\n\n')
s = s[:start] + new + s[end:]
open('LockEngine.cs', 'w').write(s)

sub('App.axaml.cs', [
    ('        public static MainWindow MainWin;',
     '        public static MainWindow MainWin;\n        public static int RunningGuards;          // 正处于"解锁运行中"的应用数（退出前提示）'),
    ('        public void ShutdownApp()\n        {\n            Native.RemoveTrayAndHost();\n            Lifetime?.Shutdown();\n        }',
     '        public async void ShutdownApp()\n        {\n'
     '            if (RunningGuards > 0)\n'
     '            {\n'
     '                bool? ok = await MsgDialog.AskAsync(\n'
     '                    $"有 {RunningGuards} 个应用正处于解锁运行中。\\n现在退出的话，它们退出后将不会自动重新上锁（下次打开 TideLock 时会自动恢复保护）。\\n\\n确定要退出吗？",\n'
     '                    "退出 TideLock", App.ActiveWindow, "仍要退出");\n'
     '                if (ok != true) return;\n'
     '            }\n'
     '            Native.RemoveTrayAndHost();\n'
     '            Lifetime?.Shutdown();\n'
     '        }'),
])
sub('MsgDialog.axaml.cs', [
    ('        void OnOk(object s, RoutedEventArgs e) => Close(true);',
     '        public static async System.Threading.Tasks.Task<bool?> AskAsync(string text, string title, Window owner = null, string okText = "确定")\n'
     '        {\n'
     '            var dlg = new MsgDialog();\n'
     '            dlg.TitleText.Text = title; dlg.BodyText.Text = text;\n'
     '            dlg.CancelBtn.IsVisible = true;\n'
     '            dlg.OkBtn.Content = okText;\n'
     '            owner ??= App.ActiveWindow;\n'
     '            if (owner != null && owner.IsVisible) return await dlg.ShowDialog<bool?>(owner);\n'
     '            dlg.Show();\n'
     '            return null;\n'
     '        }\n\n'
     '        void OnOk(object s, RoutedEventArgs e) => Close(true);'),
])
sub('MsgDialog.axaml', [
    ('<Button Classes="md3" Content="确定" Click="OnOk" IsDefault="True" MinWidth="80"/>',
     '<Button x:Name="OkBtn" Classes="md3" Content="确定" Click="OnOk" IsDefault="True" MinWidth="80"/>'),
])

# D. 禁止锁定 TideLock 自身；列表隐藏自身目录；根目录 EXE 也扫描
sub('AppsPage.axaml.cs', [
    ('        async void LockFlow(AppItem item)\n        {\n            if (!LockEngine.IsPEFile(item.ExePath))',
     '        async void LockFlow(AppItem item)\n        {\n'
     '            var selfDir = Path.GetDirectoryName(Environment.ProcessPath) ?? "";\n'
     '            if (selfDir.Length > 0 && item.ExePath.StartsWith(selfDir, StringComparison.OrdinalIgnoreCase))\n'
     '            { MsgDialog.Show("不能锁定 TideLock 自身的文件（会导致解锁窗无法启动）。", error: true); return; }\n'
     '            if (!LockEngine.IsPEFile(item.ExePath))'),
])
sub('AppScanner.cs', [
    ('            var list = new List<AppItem>(seen.Values);\n            list.Sort(',
     '            // 不列出 TideLock 自身目录下的文件\n'
     '            var selfDir = Path.GetDirectoryName(Environment.ProcessPath) ?? "";\n'
     '            var list = seen.Values.Where(a => selfDir.Length == 0 ||\n'
     '                    !a.ExePath.StartsWith(selfDir, StringComparison.OrdinalIgnoreCase)).ToList();\n'
     '            list.Sort('),
    ('                    foreach (var sub in Directory.EnumerateDirectories(d))\n                    {',
     '                    foreach (var f in Directory.EnumerateFiles(d, "*.exe", SearchOption.TopDirectoryOnly))\n'
     '                    {\n'
     '                        if (seen.ContainsKey(f) || f.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0) continue;\n'
     '                        seen[f] = new AppItem { ExePath = f, Name = Path.GetFileNameWithoutExtension(f), SourceDir = d };\n'
     '                    }\n'
     '                    foreach (var sub in Directory.EnumerateDirectories(d))\n                    {'),
])

# E. 密码长度上限与解锁窗一致
for f in ['FirstRunWindow.axaml', 'PasswordDialog.axaml', 'ChangeMasterDialog.axaml', 'ManageDialog.axaml', 'UnlockStoreWindow.axaml']:
    s = open(f).read()
    s2 = re.sub(r'(PasswordChar="●")', r'\1 MaxLength="64"', s)
    open(f, 'w').write(s2)

print("PATCH OK")
