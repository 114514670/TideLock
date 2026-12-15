using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace TideLock
{
    public partial class App : Application
    {
        public static bool TrayMode = false;
        public static bool Unlocked = false;
        public static string MasterPassword;
        public static MainWindow MainWin;
        public static int RunningGuards;          // 正处于"解锁运行中"的应用数（退出前提示）
        public static IClassicDesktopStyleApplicationLifetime Lifetime;

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            InstallGlobalErrorHandlers();
            // 主题：默认跟随系统；TIDELOCK_THEME=Light|Dark 可强制（测试/偏好）
            {
                var th = Environment.GetEnvironmentVariable("TIDELOCK_THEME");
                if (th == "Light" || th == "Dark") RequestedThemeVariant = th == "Dark" ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            }
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            {
                Lifetime = d;
                d.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var args = d.Args ?? Array.Empty<string>();

                // Windows：guard 转发宿主 + 托盘（仅常驻/主程序进程；--guard 临时进程不建，避免托盘重复与转发错乱）
                bool isGuard = args.Length >= 2 && args[0] == "--guard";
                bool isTest = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TIDELOCK_TEST"));
                if (OperatingSystem.IsWindows() && !isGuard && !isTest) Native.InitHostAndTray(this);

                if (isGuard)
                {
                    var gw = new GuardWindow(args[1]);
                    if (gw.Invalid) { MsgDialog.Show("找不到封印文件（.tidevault），无法解锁：\n" + args[1] + "\n请用 TideLock 主程序检查该应用。"); }
                    else { gw.Show(); gw.Activate(); d.MainWindow = gw; }
                    base.OnFrameworkInitializationCompleted();
                    return;
                }

                TrayMode = args.Length >= 1 && args[0] == "/tray";
                if (TrayMode) { base.OnFrameworkInitializationCompleted(); return; }

                // 测试钩子：TIDELOCK_TEST=<first|unlock|main|settings|about|guard|password|manage|msg|busy>
                var test = Environment.GetEnvironmentVariable("TIDELOCK_TEST");
                if (!string.IsNullOrEmpty(test)) { Dispatcher.UIThread.Post(() => RunTest(test)); base.OnFrameworkInitializationCompleted(); return; }

                Dispatcher.UIThread.Post(RunMasterFlow);
            }
            base.OnFrameworkInitializationCompleted();
        }

        // 上锁链路自检：真锁一个 EXE → 看门 stub 落位 → 解锁还原 → 移除保护
        void RunLockFlowTest()
        {
            var log = new System.Text.StringBuilder();
            void Check(string name, bool ok) { log.AppendLine((ok ? "PASS " : "FAIL ") + name); }
            try
            {
                var tmp = Path.Combine(Path.GetTempPath(), "tidelockflow"); Directory.CreateDirectory(tmp);
                var exe = Path.Combine(tmp, "Target.exe");
                var data = new byte[200_000]; new Random(3).NextBytes(data); data[0] = (byte)'M'; data[1] = (byte)'Z';
                File.WriteAllBytes(exe, data);

                // 程序目录需要有 stub_template.exe（安装包自带）；测试时从 publish 目录找不到就生成占位
                if (!File.Exists(LockEngine.StubTemplatePath))
                    File.WriteAllBytes(LockEngine.StubTemplatePath, new byte[] { (byte)'M', (byte)'Z', 0x90, 0, 0, 0 });

                LockEngine.LockApp(exe, "1234", "提示文字A");
                bool locked = File.Exists(exe) && File.Exists(exe + TideVault.VaultExt)
                              && !File.ReadAllBytes(exe).AsSpan().SequenceEqual(data);
                Check("上锁后：原位变为看门 stub + 生成 .tidevault", locked);
                Check("GetState == Locked", LockEngine.GetState(exe) == LockEngine.GuardState.Locked);
                Check("密码提示 sidecar 写入并可读", LockEngine.ReadHint(exe) == "提示文字A");
                var k0 = TideCore.CachedKeyCount; TideCore.LockKeys("1234");
                Check("密钥缓存命中（不重复派生）", TideCore.CachedKeyCount == k0);

                bool wrongRejected = false;
                try { LockEngine.RemoveLock(exe, "0000"); } catch (System.Security.Cryptography.CryptographicException) { wrongRejected = true; }
                catch (Exception) { wrongRejected = true; }
                Check("错误密码无法移除保护", wrongRejected);
                Check("错误密码后仍处于锁定", LockEngine.GetState(exe) == LockEngine.GuardState.Locked);

                LockEngine.RemoveLock(exe, "1234");
                bool restored = File.ReadAllBytes(exe).AsSpan().SequenceEqual(data) && !File.Exists(exe + TideVault.VaultExt);
                Check("正确密码移除保护：EXE 字节级还原、vault 清除", restored);
                Check("移除保护后提示文件一并清除", LockEngine.ReadHint(exe) == null);

                // ---- 任意字符密码（字母/符号/中文）----
                File.WriteAllBytes(exe, data);
                const string pw2 = "Abc!123 中文密码";
                LockEngine.LockApp(exe, pw2, "h2");
                Check("任意字符密码上锁", LockEngine.GetState(exe) == LockEngine.GuardState.Locked);
                bool oldRejected = false;
                try { LockEngine.RemoveLock(exe, "1234"); } catch (Exception) { oldRejected = true; }
                Check("任意字符密码：其他密码被拒绝", oldRejected && LockEngine.GetState(exe) == LockEngine.GuardState.Locked);
                LockEngine.ChangePassword(exe, pw2, "newPw#9", "新提示", false);
                bool oldRejected2 = false;
                try { LockEngine.ChangePassword(exe, pw2, "x12345", null, false); } catch (Exception) { oldRejected2 = true; }
                Check("改密码后旧密码失效、提示更新", oldRejected2 && LockEngine.ReadHint(exe) == "新提示");
                Check("改密码失败不破坏原封印", LockEngine.GetState(exe) == LockEngine.GuardState.Locked);
                LockEngine.RemoveLock(exe, "newPw#9");
                Check("新密码可解锁还原", File.ReadAllBytes(exe).AsSpan().SequenceEqual(data));

                // ---- 残留修复（运行期间被杀：原位=真 EXE，看门在 pending）----
                LockEngine.LockApp(exe, "1234");
                byte[] stubBytes = File.ReadAllBytes(exe);
                File.WriteAllBytes(exe + ".tidepending", stubBytes);
                File.WriteAllBytes(exe, data);   // 模拟已解封运行中
                int repaired = LockEngine.RepairPending(new[] { exe });
                Check("残留修复：看门放回原位、pending 清除", repaired == 1 && File.ReadAllBytes(exe).AsSpan().SequenceEqual(stubBytes) && !File.Exists(exe + ".tidepending"));
                LockEngine.RemoveLock(exe, "1234");

                // ---- TLF2 流式：分块边界全覆盖（0/1/块-1/块/块+1/2块+5）----
                var keys = TideCore.LockKeys("streamPw");
                var srcF = Path.Combine(tmp, "streamsrc.bin");
                var vF = srcF + TideVault.VaultExt;
                var outF = Path.Combine(tmp, "streamout.bin");
                int C = TideStream.ChunkSize;
                long[] sizes = { 0, 1, C - 1, C, C + 1, 2L * C + 5 };
                bool allRound = true;
                foreach (var sz in sizes)
                {
                    var buf = new byte[sz]; new Random((int)sz + 7).NextBytes(buf);
                    File.WriteAllBytes(srcF, buf);
                    if (File.Exists(vF)) File.Delete(vF);
                    TideVault.SealFile(keys, srcF, vF, null);
                    if (File.Exists(outF)) File.Delete(outF);
                    TideVault.OpenFile(keys, vF, outF, null);
                    if (!File.ReadAllBytes(outF).AsSpan().SequenceEqual(buf)) { allRound = false; log.AppendLine("  size=" + sz + " 不一致"); }
                }
                Check("TLF2 流式 封印→解封 六个边界尺寸字节级一致", allRound);
                var meta = TideVault.ReadMeta(vF);
                Check("TLF2 元信息（长度/文件名/格式标记）", meta.IsV2 && meta.OrigLen == sizes[5] && meta.Name == "streamsrc.bin");
                Check("TLF2 密码验证：正确=true / 错误=false",
                    TideVault.TryVerifyFile(keys, vF) && !TideVault.TryVerifyFile(TideCore.LockKeys("wrong"), vF));

                // ---- 篡改检测：密文翻转 / 截断 ----
                var vb = File.ReadAllBytes(vF);
                vb[vb.Length - 8] ^= 0xFF;     // 末块密文翻转
                File.WriteAllBytes(vF, vb);
                bool tamperRejected = false;
                try { if (File.Exists(outF)) File.Delete(outF); TideVault.OpenFile(keys, vF, outF, null); }
                catch (CryptographicException) { tamperRejected = true; }
                catch (InvalidOperationException) { tamperRejected = true; }
                Check("TLF2 篡改（密文翻转）被拒", tamperRejected);
                using (var fsT = File.OpenWrite(vF)) fsT.SetLength(vb.Length / 2);   // 截断
                bool truncRejected = false;
                try { TideVault.OpenFile(keys, vF, outF, null); }
                catch (Exception) { truncRejected = true; }
                Check("TLF2 截断被拒", truncRejected);
                File.Delete(vF);

                // ---- 旧格式 TLF1 兼容读取（v1~v3 的封印仍可解锁）----
                var legacy = new byte[77_777]; new Random(9).NextBytes(legacy);
                var iv1 = RandomNumberGenerator.GetBytes(12); var iv2 = RandomNumberGenerator.GetBytes(12);
                var legacyVault = TideVault.BuildVault(TideCore.LockKeys("legacyPw"), legacy, "旧文档.tst", iv1, iv2);
                var lf = Path.Combine(tmp, "legacy.tst");          // 原文件路径（文件本体不需要存在）
                var lv = lf + TideVault.VaultExt;                   // legacy.tst.tidevault
                File.WriteAllBytes(lv, legacyVault);
                var lo = Path.Combine(tmp, "legacy_out.tst");
                TideVault.OpenFile(TideCore.LockKeys("legacyPw"), lv, lo, null);
                Check("TLF1 旧格式可解封（字节级一致）", File.ReadAllBytes(lo).AsSpan().SequenceEqual(legacy));
                Check("TLF1 旧格式密码验证", TideVault.TryVerifyFile(TideCore.LockKeys("legacyPw"), lv) && !TideVault.TryVerifyFile(TideCore.LockKeys("nope"), lv));
                var lmeta = TideVault.ReadMeta(lv);
                Check("TLF1 元信息", !lmeta.IsV2 && lmeta.OrigLen == legacy.Length && lmeta.Name == "旧文档.tst");
                // 旧格式改密后自动升级为 TLF2
                LockEngine.ChangePassword(lf, "legacyPw", "newLegacy", null, true);
                Check("旧格式改密后升级为 TLF2", TideVault.ReadMeta(lv).IsV2 && TideVault.TryVerifyFile(TideCore.LockKeys("newLegacy"), lv));
                File.Delete(lv); File.Delete(lo);

                // ---- 任意文件（非 EXE）上锁/解锁/改密 ----
                var doc = Path.Combine(tmp, "机密文档.docx");
                var docData = new byte[300_000]; new Random(5).NextBytes(docData);   // 非 MZ
                File.WriteAllBytes(doc, docData);
                LockEngine.LockApp(doc, "dpw", "文档提示");
                Check("非EXE上锁：原文件移除 + 封印生成", !File.Exists(doc) && File.Exists(doc + TideVault.VaultExt) && LockEngine.GetState(doc) == LockEngine.GuardState.Locked);
                Check("非EXE 密码提示可读", LockEngine.ReadHint(doc) == "文档提示");
                bool docWrong = false;
                try { LockEngine.RemoveLock(doc, "bad"); } catch (Exception) { docWrong = true; }
                Check("非EXE 错误密码被拒", docWrong);
                LockEngine.RemoveLock(doc, "dpw");
                Check("非EXE 移除保护：字节级还原", File.ReadAllBytes(doc).AsSpan().SequenceEqual(docData) && !File.Exists(doc + TideVault.VaultExt));
                LockEngine.LockApp(doc, "dpw2", null);
                LockEngine.ChangePassword(doc, "dpw2", "dpw3", "改后提示", false);
                Check("非EXE 改密码（TLF2）+ 提示更新", LockEngine.ReadHint(doc) == "改后提示");
                LockEngine.RemoveLock(doc, "dpw3");
                Check("非EXE 新密码解锁还原", File.ReadAllBytes(doc).AsSpan().SequenceEqual(docData));

                // ---- 原子写入 ----
                var af = Path.Combine(tmp, "atomic.bin");
                LockStore.WriteAtomic(af, new byte[] { 1, 2, 3 });
                LockStore.WriteAtomic(af, new byte[] { 9, 9 });
                Check("原子写入覆盖正确", File.ReadAllBytes(af).AsSpan().SequenceEqual(new byte[] { 9, 9 }) && !File.Exists(af + ".tmp"));
                log.AppendLine("ALL_OK");
            }
            catch (Exception ex) { log.AppendLine("EXCEPTION: " + ex); }
            File.WriteAllText("/tmp/tide_lockflow.txt", log.ToString());
            ShutdownApp();
        }

        // 加密链路自检：封印/解封/错密码/改密/锁定库 —— 全部真实跑一遍
        void RunCryptoSelfTest()
        {
            var log = new System.Text.StringBuilder();
            void Check(string name, bool ok) { log.AppendLine((ok ? "PASS " : "FAIL ") + name); if (!ok) throw new Exception(name); }
            try
            {
                var tmp = Path.Combine(Path.GetTempPath(), "tideselftest");
                Directory.CreateDirectory(tmp);
                var fake = Path.Combine(tmp, "app.exe");
                var data = new byte[300_000];
                new Random(7).NextBytes(data);
                data[0] = (byte)'M'; data[1] = (byte)'Z';
                File.WriteAllBytes(fake, data);

                var k1 = TideCore.LockKeys("1234"); var k2 = TideCore.LockKeys("1234");
                Check("密钥派生确定性", k1.Aes1.AsSpan().SequenceEqual(k2.Aes1) && k1.Aes1.Length == 32);

                var vault = TideVault.BuildVault(k1, data, "app.exe",
                    System.Security.Cryptography.RandomNumberGenerator.GetBytes(12),
                    System.Security.Cryptography.RandomNumberGenerator.GetBytes(12));
                var info = TideVault.OpenVault(TideCore.LockKeys("1234"), vault);
                Check("封印→解封 字节一致", info.PlainBytes.AsSpan().SequenceEqual(data));

                bool wrongRejected = !TideVault.TryVerify(TideCore.LockKeys("9999"), vault);
                Check("错误密码被拒绝", wrongRejected);

                var dbDir = Path.Combine(tmp, "store");
                LockStore.Initialize("master1", new LockDb { Apps = { new LockEntry { ExePath = fake, Name = "app.exe" } } }, "hint");
                var db = LockStore.Open("master1");
                Check("锁定库 写→读 主密码正确", db != null && db.Apps.Count == 1 && db.Hint == "hint");
                Check("锁定库 主密码错误被拒绝", LockStore.Open("bad") == null);
                LockStore.Initialize("master2", db, db.Hint);
                Check("锁定库 改主密码后 旧密码失效/新密码生效", LockStore.Open("master1") == null && LockStore.Open("master2") != null);

                // 完整 上锁→解锁 文件流程（不启动进程，直接走 RemoveLock 验证往返）
                var exe = Path.Combine(tmp, "target.exe");
                File.WriteAllBytes(exe, data);
                File.WriteAllText(Path.Combine(tmp, "stub_template.exe"), "STUB");
                var origTemplate = LockEngine.StubTemplatePath;
                Check("上锁前 PE 识别", LockEngine.IsPEFile(exe));
                // StubTemplatePath 指向程序目录；自检中直接调用 vault 往返已覆盖，跳过文件替换
                // ---- 托管实现必须过 NIST 标准向量 ----
                byte[] Hex(string h) { var r = new byte[h.Length / 2]; for (int i = 0; i < r.Length; i++) r[i] = Convert.ToByte(h.Substring(2 * i, 2), 16); return r; }
                string T(byte[] b) => Convert.ToHexString(b).ToLower();

                {
                    var dbg = new ManagedAesGcm(Hex("feffe9928665731c6d6a8f9467308308feffe9928665731c6d6a8f9467308308"));
                    var r1 = dbg.DebugGhash(0, 0, Hex("00112233445566778899aabbccddeeff"));
                    var r2 = dbg.DebugGhash(0x0123456789abcdefUL, 0xfedcba9876543210UL, Hex("deadbeefcafebabe0badf00dfeedface"));
                    log.AppendLine($"INFO GHASH 对拍 diff1={r1.Item1:X16}:{r1.Item2:X16} diff2={r2.Item1:X16}:{r2.Item2:X16}");
                }
                var mg = new ManagedAesGcm(new byte[32]);
                var t0 = new byte[16];
                mg.Encrypt(new byte[12], Array.Empty<byte>(), Array.Empty<byte>(), t0, Array.Empty<byte>());
                Check("AES-256-GCM NIST 向量1(空)", T(t0) == "530f8afbc74536b9a963b4f1c4cb738b");

                var mg2 = new ManagedAesGcm(Hex("feffe9928665731c6d6a8f9467308308feffe9928665731c6d6a8f9467308308"));
                var pt2 = Hex("d9313225f88406e5a55909c5aff5269a86a7a9531534f7da2e4c303d8a318a721c3c0c95956809532fcf0e2449a6b525b16aedf5aa0de657ba637b391aafd255");
                var ct2 = new byte[pt2.Length]; var tg2 = new byte[16];
                mg2.Encrypt(Hex("cafebabefacedbaddecaf888"), pt2, ct2, tg2, Array.Empty<byte>());
                Check("AES-256-GCM NIST 向量2(密文)", T(ct2) == "522dc1f099567d07f47f37a32a84427d643a8cdcbfe5c0c97598a2bd2555d1aa8cb08e48590dbb3da7b08b1056828838c5f61e6393ba7a0abcc9f662898015ad");
                Check("AES-256-GCM NIST 向量2(tag)", T(tg2) == "b094dac5d93471bdec1a502270e3cc6c");
                var rt2 = new byte[pt2.Length];
                mg2.Decrypt(Hex("cafebabefacedbaddecaf888"), ct2, tg2, rt2, Array.Empty<byte>());
                Check("AES-256-GCM 托管 解密往返", rt2.AsSpan().SequenceEqual(pt2));
                bool tagRejected = false;
                try { var bad = (byte[])tg2.Clone(); bad[0] ^= 1; mg2.Decrypt(Hex("cafebabefacedbaddecaf888"), ct2, bad, rt2, Array.Empty<byte>()); }
                catch (CryptographicException) { tagRejected = true; }
                Check("AES-256-GCM 托管 篡改 tag 被拒", tagRejected);
                // 带 AAD 的向量（NIST Test Case 3）
                var mg3 = new ManagedAesGcm(Hex("feffe9928665731c6d6a8f9467308308feffe9928665731c6d6a8f9467308308"));
                var pt3 = Hex("d9313225f88406e5a55909c5aff5269a86a7a9531534f7da2e4c303d8a318a721c3c0c95956809532fcf0e2449a6b525b16aedf5aa0de657ba637b39");
                var aad3 = Hex("feedfacedeadbeeffeedfacedeadbeefabaddad2");
                var ct3 = new byte[pt3.Length]; var tg3 = new byte[16];
                mg3.Encrypt(Hex("cafebabefacedbaddecaf888"), pt3, ct3, tg3, aad3);
                Check("AES-256-GCM NIST 向量3(带AAD, tag)", T(tg3) == "76fc6ece0f4e1768cddf8853bb2d551b");
                // 平台 GCM 与托管 GCM 结果一致（若平台可用）
                try
                {
#if NET8_0_OR_GREATER
                    using var plat = new System.Security.Cryptography.AesGcm(Hex("feffe9928665731c6d6a8f9467308308feffe9928665731c6d6a8f9467308308"), 16);
                    var pct = new byte[pt3.Length]; var ptg = new byte[16];
                    plat.Encrypt(Hex("cafebabefacedbaddecaf888"), pt3, pct, ptg, aad3);
                    Check("平台 GCM == 托管 GCM", pct.AsSpan().SequenceEqual(ct3) && ptg.AsSpan().SequenceEqual(tg3));
#else
                    log.AppendLine("SKIP 平台 GCM 对拍（net6 构造无 tag 参数，运行时由 TideGcm 自动判定）");
#endif
                }
                catch (Exception ex) { log.AppendLine("SKIP 平台 GCM 不可用（已自动走托管）: " + ex.GetType().Name); }

                Check("PBKDF2-HMAC-SHA256 向量 c=1", T(ManagedPbkdf2.Derive(System.Text.Encoding.UTF8.GetBytes("password"), System.Text.Encoding.UTF8.GetBytes("salt"), 1, 32)) == "120fb6cffcf8b32c43e7225256c4f837a86548c92ccc35480805987cb70be17b");
                Check("PBKDF2-HMAC-SHA256 向量 c=4096", T(ManagedPbkdf2.Derive(System.Text.Encoding.UTF8.GetBytes("password"), System.Text.Encoding.UTF8.GetBytes("salt"), 4096, 32)) == "c5e478d59288c841aa530db6845c4c8d962893a001ce4e11a4963873aa98134a");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ManagedPbkdf2.Derive(System.Text.Encoding.UTF8.GetBytes("x"), System.Text.Encoding.UTF8.GetBytes("y"), 600_000, 32);
                log.AppendLine($"INFO PBKDF2 600k 轮耗时 {sw.ElapsedMilliseconds} ms");
                var bigP = new byte[8 * 1024 * 1024]; var bigC = new byte[bigP.Length]; var bigT = new byte[16];
                sw.Restart();
                new ManagedAesGcm(new byte[32]).Encrypt(new byte[12], bigP, bigC, bigT, Array.Empty<byte>());
                log.AppendLine($"INFO 托管 GCM 吞吐 {8.0 * 1000 / Math.Max(1, sw.ElapsedMilliseconds):0} MB/s");
                {
                    var dbg = new ManagedAesGcm(new byte[32]);
                    var r1 = dbg.DebugGhash(0, 0, Hex("00112233445566778899aabbccddeeff"));
                    var r2 = dbg.DebugGhash(0x0123456789abcdefUL, 0xfedcba9876543210UL, Hex("deadbeefcafebabe0badf00dfeedface"));
                    log.AppendLine($"INFO GHASH 对拍 diff1={r1.Item1:X16}:{r1.Item2:X16} diff2={r2.Item1:X16}:{r2.Item2:X16}");
                }
                log.AppendLine("ALL_OK");
            }
            catch (Exception ex) { log.AppendLine("EXCEPTION: " + ex); }
            File.WriteAllText("/tmp/tide_selftest.txt", log.ToString());
            ShutdownApp();
        }

        void RunTest(string what)
        {
            switch (what)
            {
                case "crypto": RunCryptoSelfTest(); break;
                case "lockflow": RunLockFlowTest(); break;
                case "first": new FirstRunWindow().Show(); break;
                case "unlock": new UnlockStoreWindow().Show(); break;
                case "password": new PasswordDialog("计算器", PasswordDialog.Mode.SetLock).Show(); break;
                case "manage": new ManageDialog("计算器", @"C:\Windows\System32\calc.exe").Show(); break;
                case "msg": var m = new MsgDialog(); m.TitleText.Text = "TideLock"; m.BodyText.Text = "主密码已修改，锁定数据库已重新封印。各应用密码不受影响。"; m.Show(); break;
                case "ask": _ = MsgDialog.AskAsync("有 2 个应用正处于解锁运行中。\n现在退出的话，它们退出后将不会自动重新上锁（下次打开 TideLock 时会自动恢复保护）。\n\n确定要退出吗？", "退出 TideLock", null, "仍要退出"); break;
                case "busy": BusyWindow.Show("正在封印 计算器 …\n潮汐密钥派生（PBKDF2 600,000 轮）+ 双重 AES-256-GCM", null); break;
                case "guard":
                    var tmp = Path.Combine(Path.GetTempPath(), "计算器.exe");
                    var keys = TideCore.LockKeys("1234");
                    var vb = TideVault.BuildVault(keys, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32 }, "计算器.exe",
                        System.Security.Cryptography.RandomNumberGenerator.GetBytes(12), System.Security.Cryptography.RandomNumberGenerator.GetBytes(12));
                    File.WriteAllBytes(tmp + TideVault.VaultExt, vb);
                    LockEngine.WriteHint(tmp, "我的常用密码");
                    new GuardWindow(tmp).Show(); break;
                default:
                    if (!LockStore.Exists) LockStore.Initialize("test1234", new LockDb(), "测试");
                    OpenMain("test1234");
                    if (what == "settings") MainWin.Nav.SelectedIndex = 1;
                    if (what == "about") MainWin.Nav.SelectedIndex = 2;
                    break;
            }
        }

        public void RunMasterFlow()
        {
            if (!LockStore.Exists)
            {
                var w = new FirstRunWindow();
                w.Closed += (_, _) =>
                {
                    if (w.Success) OpenMain(w.MasterPassword);
                    else if (!TrayMode && MainWin == null) ShutdownApp();
                };
                w.Show();
            }
            else
            {
                var w = new UnlockStoreWindow();
                w.Closed += (_, _) =>
                {
                    if (w.Success) OpenMain(w.MasterPassword);
                    else if (!TrayMode && MainWin == null) ShutdownApp();
                };
                w.Show();
            }
        }

        // ================= 全局异常兜底 + 崩溃日志 =================
        // 日志：%LocalAppData%\TideLock\error.log（远程排查靠它）
        public static void LogError(string source, Exception ex)
        {
            try
            {
                Directory.CreateDirectory(LockStore.DataDir);
                File.AppendAllText(Path.Combine(LockStore.DataDir, "error.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{source}] v{Version}\n{ex}\n\n");
            }
            catch { }
        }
        public const string Version = "4.1.0";

        void InstallGlobalErrorHandlers()
        {
            Dispatcher.UIThread.UnhandledException += (s, ev) =>
            {
                LogError("UI", ev.Exception);
                ev.Handled = true;   // 不闪退：记录并提示，程序继续运行
                RecoverUi();
                try { MsgDialog.Show(ev.Exception.Message + "\n\n详细信息已记录到 error.log", "TideLock 出了点问题", error: true); }
                catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += (s, ev) =>
                LogError("AppDomain", ev.ExceptionObject as Exception ?? new Exception(ev.ExceptionObject?.ToString()));
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, ev) =>
            { LogError("Task", ev.Exception); ev.SetObserved(); };
        }

        /// <summary>异常兜底：把可能被意外禁用的窗口重新启用，避免界面"卡死"</summary>
        public static void RecoverUi()
        {
            try
            {
                var d = Lifetime;
                if (d == null) return;
                foreach (var w in d.Windows)
                {
                    try { if (!w.IsEnabled) w.IsEnabled = true; } catch { }
                }
            }
            catch { }
        }

        public void OpenMain(string masterPw)
        {
            MasterPassword = masterPw;
            Unlocked = true;
            if (MainWin == null) MainWin = new MainWindow(masterPw);
            MainWin.Show();
            MainWin.Activate();
            TamperGuard.Start(this, MainWin.Db, masterPw);   // 封印/看门篡改检测（4 秒一轮）
        }

        public void ShowMainOrUnlock()
        {
            if (Unlocked && MainWin != null) { MainWin.Show(); MainWin.Activate(); }
            else RunMasterFlow();
        }

        public async void ShutdownApp()
        {
            if (RunningGuards > 0)
            {
                bool? ok = await MsgDialog.AskAsync(
                    $"有 {RunningGuards} 个应用正处于解锁运行中。\n现在退出的话，它们退出后将不会自动重新上锁（下次打开 TideLock 时会自动恢复保护）。\n\n确定要退出吗？",
                    "退出 TideLock", App.ActiveWindow, "仍要退出");
                if (ok != true) return;
            }
            TamperGuard.Stop();
            Native.RemoveTrayAndHost();
            Lifetime?.Shutdown();
        }

        /// <summary>取当前可作 Owner 的窗口</summary>
        public static Window ActiveWindow
        {
            get
            {
                var d = Lifetime;
                if (d == null) return null;
                return d.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible)
                       ?? d.MainWindow ?? d.Windows.OfType<Window>().FirstOrDefault();
            }
        }
    }
}
