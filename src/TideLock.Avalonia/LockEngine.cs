// ============================================================
//  LockEngine —— 上锁 / 解锁运行 / 补锁核心流程
//  上锁: 原EXE → 潮汐封印 .tidevault + 通用看门stub落位
//  解锁: 密码验证 → 还原 → 运行 → 退出后自动重新封印
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace TideLock
{
    public static class LockEngine
    {
        public static string StubTemplatePath
        {
            get
            {
                var self = Path.GetDirectoryName(Environment.ProcessPath);
                return Path.Combine(self ?? "", "stub_template.exe");
            }
        }

        public static bool IsPEFile(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (fs.Length < 64) return false;
                using var br = new BinaryReader(fs);
                return br.ReadUInt16() == 0x5A4D;   // MZ
            }
            catch { return false; }
        }

        // ---- 上锁 ----
        public const string HintExt = ".tidehint";

        public static void LockApp(string exePath, string password, string hint = null)
        {
            if (!IsPEFile(exePath)) throw new InvalidOperationException("不是有效的 EXE 文件");

            byte[] plain;
            try { plain = File.ReadAllBytes(exePath); }
            catch (Exception e) { throw new InvalidOperationException("无法读取目标文件：" + e.Message); }

            if (plain.Length > TideVault.MaxSealBytes)
                throw new InvalidOperationException($"文件过大（{plain.Length / 1048576.0:F0}MB，上限 512MB）");

            var keys = TideCore.LockKeys(password);
            var iv1 = RandomNumberGenerator.GetBytes(12);
            var iv2 = RandomNumberGenerator.GetBytes(12);
            var vaultBytes = TideVault.BuildVault(keys, plain, Path.GetFileName(exePath), iv1, iv2);

            var vaultPath = exePath + TideVault.VaultExt;

            // 1. 先写封印（新文件，不动原 exe）
            File.WriteAllBytes(vaultPath, vaultBytes);

            // 2. 回读校验长度，确保封印完整后才覆盖原 exe
            if (File.ReadAllBytes(vaultPath).Length != vaultBytes.Length)
            {
                try { File.Delete(vaultPath); } catch { }
                throw new InvalidOperationException("封印写入校验失败，已中止（原文件未受影响）");
            }

            // 3. stub 落位（复制模板覆盖原 exe）
            var stub = StubTemplatePath;
            if (!File.Exists(stub)) throw new InvalidOperationException("看门程序缺失：" + stub);
            File.Copy(stub, exePath, true);

            // 4. 密码提示（明文 sidecar，设置时已告知"明文可见"）
            WriteHint(exePath, hint);
        }

        public static void WriteHint(string exePath, string hint)
        {
            var hp = exePath + HintExt;
            try
            {
                if (string.IsNullOrWhiteSpace(hint)) { if (File.Exists(hp)) File.Delete(hp); }
                else File.WriteAllText(hp, hint.Trim());
            }
            catch { /* 提示写失败不影响上锁 */ }
        }

        /// <summary>更换应用密码：旧密码解封 → 新密码重新封印（原子写入，失败不影响原封印）</summary>
        public static void ChangePassword(string exePath, string oldPassword, string newPassword, string newHint, bool keepOldHint)
        {
            var vaultPath = exePath + TideVault.VaultExt;
            if (!File.Exists(vaultPath)) throw new InvalidOperationException("封印文件不存在");
            var info = OpenVault(vaultPath, oldPassword);
            var iv1 = RandomNumberGenerator.GetBytes(12);
            var iv2 = RandomNumberGenerator.GetBytes(12);
            var newVault = TideVault.BuildVault(TideCore.LockKeys(newPassword), info.PlainBytes, Path.GetFileName(exePath), iv1, iv2);
            LockStore.WriteAtomic(vaultPath, newVault);
            if (!keepOldHint) WriteHint(exePath, newHint);
        }

        static TideVault.VaultInfo OpenVault(string vaultPath, string password)
            => TideVault.OpenVault(TideCore.LockKeys(password), File.ReadAllBytes(vaultPath));

        /// <summary>
        /// 修复残留：TideLock 在应用运行期间被杀 → 原位是真 EXE、看门在 .tidepending。
        /// 保护优先：把看门放回原位（封印里仍是上锁时的原始内容）。
        /// </summary>
        public static int RepairPending(IEnumerable<string> exePaths)
        {
            int n = 0;
            foreach (var exePath in exePaths)
            {
                try
                {
                    var pending = exePath + ".tidepending";
                    if (!File.Exists(pending) || !File.Exists(exePath) || !File.Exists(exePath + TideVault.VaultExt)) continue;
                    File.Copy(pending, exePath, true);     // 看门覆盖回原位
                    File.Delete(pending);
                    n++;
                }
                catch { }
            }
            return n;
        }

        /// <summary>读取密码提示（无则 null）</summary>
        public static string ReadHint(string exePath)
        {
            var hp = exePath + HintExt;
            try { return File.Exists(hp) ? File.ReadAllText(hp).Trim() : null; }
            catch { return null; }
        }

        // ---- 移除锁定（解锁但不再运行）----
        public static void RemoveLock(string exePath, string password)
        {
            var vaultPath = exePath + TideVault.VaultExt;
            if (!File.Exists(vaultPath)) throw new InvalidOperationException("封印文件不存在");

            byte[] vaultBytes = File.ReadAllBytes(vaultPath);
            var keys = TideCore.LockKeys(password);
            var info = TideVault.OpenVault(keys, vaultBytes);   // 密码错会抛异常

            // 先还原到临时名 → 校验 MZ → 覆盖 stub（此时 stub 没在运行，可直接写）
            var tmp = exePath + ".tideunlock.tmp";
            File.WriteAllBytes(tmp, info.PlainBytes);
            if (!IsPEFile(tmp)) { File.Delete(tmp); throw new InvalidOperationException("封印内容不是有效 EXE"); }

            File.Delete(vaultPath);
            File.Move(tmp, exePath, true);   // 覆盖 stub
            try { File.Delete(exePath + ".tidepending"); } catch { }
            try { File.Delete(exePath + HintExt); } catch { }
        }

        // ---- guard 模式：解锁并运行，退出后自动重新封印 ----
        // 返回 true=完成重锁；false=用户取消
        public static bool GuardUnlockAndRun(string exePath, string password, Action<string> status)
        {
            var vaultPath = exePath + TideVault.VaultExt;
            if (!File.Exists(vaultPath)) throw new InvalidOperationException("封印文件不存在");

            byte[] vaultBytes = File.ReadAllBytes(vaultPath);
            var keys = TideCore.LockKeys(password);
            var info = TideVault.OpenVault(keys, vaultBytes);   // 密码错抛 CryptographicException

            // 还原（stub 正在运行占用 exePath：先改名，运行中的 EXE 可重命名）
            var pending = exePath + ".tidepending";
            try { File.Delete(pending); } catch { }
            File.Move(exePath, pending);
            File.WriteAllBytes(exePath, info.PlainBytes);

            status?.Invoke("已解锁，正在启动…");
            App.RunningGuards++;
            try
            {


            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
                UseShellExecute = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) throw new InvalidOperationException("目标启动失败");

            proc.WaitForExit();

            status?.Invoke("目标已退出，正在重新封印…");

            // 重新封印（无论退出码）
            byte[] again;
            try { again = File.ReadAllBytes(exePath); }
            catch
            {
                // 目标被用户移走/改名：保留封印与 stub，提示
                TryRestoreStub(exePath, pending);
                throw new InvalidOperationException("目标文件在运行后被改动/移动，已还原看门程序。请检查该应用。");
            }

            var iv1 = RandomNumberGenerator.GetBytes(12);
            var iv2 = RandomNumberGenerator.GetBytes(12);
            var vault2 = TideVault.BuildVault(keys, again, Path.GetFileName(exePath), iv1, iv2);
            LockStore.WriteAtomic(vaultPath, vault2);      // 原子写入：重新封印中断不会损坏封印

            TryRestoreStub(exePath, pending);
            return true;
            }
            finally { App.RunningGuards--; }
        }

        static void TryRestoreStub(string exePath, string pending)
        {
            var stub = StubTemplatePath;
            if (File.Exists(stub)) File.Copy(stub, exePath, true);
            try { File.Delete(pending); } catch { }
        }

        // ---- 状态检测 ----
        public enum GuardState { Locked, Unprotected, Missing }

        public static GuardState GetState(string exePath)
        {
            var vaultPath = exePath + TideVault.VaultExt;
            bool vault = File.Exists(vaultPath);
            bool exe = File.Exists(exePath);
            if (vault && exe) return GuardState.Locked;
            if (vault && !exe) return GuardState.Unprotected;   // 中断残留：有封印无看门
            if (!vault && !exe) return GuardState.Missing;
            return GuardState.Missing;   // 有 exe 无 vault：不属于锁定域
        }
    }
}
