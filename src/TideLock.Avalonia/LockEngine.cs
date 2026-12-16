// ============================================================
//  LockEngine —— 上锁 / 解锁使用 / 补锁核心流程（任意文件）
//  EXE:   原EXE → 潮汐封印 .tidevault + 看门 stub 落位（双击弹解锁窗）
//  其它文件: 原文件 → .tidevault（原文件移除；解锁=还原+关联程序打开，
//            关联程序退出后自动重新封印）
//  封印格式: v4.0 起写入 TLF2（流式、任意大小）；读取兼容 TLF1
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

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

        public const string HintExt = ".tidehint";
        public const string PendingExt = ".tidepending";     // EXE: 看门临时位；文件: 解锁中标记

        public static bool IsExeKind(string path) => IsPEFile(path) || path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".com", StringComparison.OrdinalIgnoreCase);

        // ================= 上锁（任意文件） =================
        public static void LockApp(string path, string password, string hint = null, Action<long, long> progress = null)
        {
            if (!File.Exists(path)) throw new InvalidOperationException("文件不存在");
            if (IsLocked(path)) throw new InvalidOperationException("该文件已处于锁定状态");
            // 空文件封印后无法用任何密码通过 GCM 认证块验证（TLF2 空文件不含认证块），
            // 会导致「无法移除保护 / 无法改密」。空文件无加密意义，直接在入口拒绝。
            if (new FileInfo(path).Length == 0) throw new InvalidOperationException("空文件无需加密，请选择一个包含内容的文件。");

            bool isExe = IsExeKind(path);
            var keys = TideCore.LockKeys(password);
            var vaultPath = path + TideVault.VaultExt;

            // 1. 流式写入封印临时文件（不动原文件）
            var tmp = vaultPath + ".sealing.tmp";
            try
            {
                TideVault.SealFile(keys, path, tmp, progress);

                // 2. 回读校验（元信息 + 密码可解）确保封印完整，才动原文件
                var meta = TideVault.ReadMeta(tmp);
                var srcLen = new FileInfo(path).Length;
                if (meta.OrigLen != srcLen) throw new InvalidOperationException("封印校验失败（长度不符）");
                if (!TideVault.TryVerifyFile(keys, tmp)) throw new InvalidOperationException("封印校验失败（无法解密）");

                // 3. 原子替换为正式封印
                if (File.Exists(vaultPath)) File.Delete(vaultPath);
                File.Move(tmp, vaultPath);
                tmp = null;
            }
            finally
            {
                try { if (tmp != null && File.Exists(tmp)) File.Delete(tmp); } catch { }
            }

            try
            {
                if (isExe)
                {
                    // 4a. 看门 stub 落位（覆盖原 exe 位置；文件被占用会失败）
                    var stub = StubTemplatePath;
                    if (!File.Exists(stub)) throw new InvalidOperationException("看门程序缺失：" + stub);
                    File.Copy(stub, path, true);
                }
                else
                {
                    // 4b. 普通文件：封印完成后移除原文件（内容已在封印里）
                    File.Delete(path);
                }
            }
            catch (Exception e)
            {
                // 尾部失败 → 回滚封印，原文件保持原样
                TryDeleteVaultQuiet(vaultPath);
                throw new InvalidOperationException("原文件替换失败（可能正被占用）：" + e.Message + " 已回滚，原文件未受影响。");
            }

            WriteHint(path, hint);
            Integrity.WriteMarker(vaultPath);     // 记录指纹：供篡改检测与本进程认账
        }

        static void TryDeleteVaultQuiet(string vaultPath)
        {
            try { File.Delete(vaultPath); } catch { }
        }

        public static void WriteHint(string path, string hint)
        {
            var hp = path + HintExt;
            try
            {
                if (string.IsNullOrWhiteSpace(hint)) { if (File.Exists(hp)) File.Delete(hp); }
                else File.WriteAllText(hp, hint.Trim());
            }
            catch { /* 提示写失败不影响上锁 */ }
        }

        /// <summary>读取密码提示（无则 null）</summary>
        public static string ReadHint(string path)
        {
            var hp = path + HintExt;
            try { return File.Exists(hp) ? File.ReadAllText(hp).Trim() : null; }
            catch { return null; }
        }

        // ================= 解锁使用（EXE 或普通文件） =================
        // EXE: 还原 → 运行 → 退出后重新封印（看门模式）
        // 文件: 还原 → 关联程序打开 → 等待其退出 → 重新封印
        public static void GuardUnlockAndRun(string path, string password, Action<string> status, Action<long, long> progress = null)
        {
            var vaultPath = TideVault.ExistingVault(path);
            if (vaultPath == null) throw new InvalidOperationException("封印文件不存在");
            var keys = TideCore.LockKeys(password);

            bool isExe = IsExeKind(path);
            var pending = path + PendingExt;

            status?.Invoke("正在解锁…");
            try
            {
                if (isExe)
                {
                    // EXE 流程：看门占着 path → 先挪走（密码错时回滚放回）
                    if (File.Exists(path)) { try { File.Delete(pending); } catch { } File.Move(path, pending); }
                    else if (File.Exists(pending)) File.Delete(pending);
                    RestoreTo(keys, vaultPath, path, progress);
                }
                else
                {
                    // 文件流程：还原到原位（原文件本不存在），pending 记录"解锁中"
                    if (File.Exists(path)) throw new InvalidOperationException("原文件已存在（请先在 TideLock 中检查该锁定项）");
                    File.WriteAllText(pending, "");
                    RestoreTo(keys, vaultPath, path, progress);
                }
            }
            catch
            {
                // 回滚：看门放回原位 / 清除 pending 标记，保持锁定态不变
                if (isExe) TryRestoreStub(path, pending);
                else { try { File.Delete(pending); } catch { } }
                throw;
            }

            status?.Invoke("已解锁，正在打开…");
            App.RunningGuards++;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = path,
                    WorkingDirectory = Path.GetDirectoryName(path) ?? "",
                    UseShellExecute = true
                };
                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    // 关联程序不回进程句柄（少数关联）：无法自动重封，保持解锁状态并提示
                    if (!isExe) { try { File.Delete(pending); } catch { } }
                    throw new InvalidOperationException("已用关联程序打开，但无法监视其退出；用完后请手动重新上锁该文件。");
                }

                proc.WaitForExit();
                if (isExe)
                {
                    WaitForSameNamedProcesses(path);   // 托盘/单实例类应用：句柄提前退出时继续等真正的进程
                    WaitFileUnlocked(path);            // 等文件句柄释放，避免重封/回填看门时被占用
                }
                else
                {
                    // 普通文件：ShellExecute 返回的常是"启动器中转进程"，会立刻退出，
                    // 而真正的关联程序可能还没来得及对文件加锁。若此刻直接重封，
                    // 用户刚打开正在查看/编辑的文件就会被加密。给一个宽限期 + 连续独占确认。
                    status?.Invoke("已打开，等待查看窗口关闭后自动重新封印…");
                    System.Threading.Thread.Sleep(1500);
                    WaitFileUnlockedStable(path);
                }
                status?.Invoke("查看完毕，正在重新封印…");
                Reseed(keys, path, vaultPath, progress);
                if (!isExe) { File.Delete(path); try { File.Delete(pending); } catch { } }   // 普通文件：重新封印后移除原位文件并清标记
            }
            finally
            {
                if (isExe && File.Exists(pending))
                {
                    // 回填看门：重试直到文件句柄释放；失败则保留 pending（TamperGuard 会跳过该条，不会误报篡改）
                    var stub = StubTemplatePath;
                    bool ok = false;
                    for (int i = 0; i < 40 && File.Exists(stub); i++)
                    {
                        try { File.Copy(stub, path, true); ok = true; break; }
                        catch { System.Threading.Thread.Sleep(250); }
                    }
                    if (ok) { try { File.Delete(pending); } catch { } }
                    else App.LogError("ResealStub", new IOException("看门程序回填失败，已保留解锁标记：" + path));
                }
                App.RunningGuards--;
            }
        }

        /// <summary>等待同名进程全部退出（应用可能先交棒给另一个进程/托盘进程）</summary>
        static void WaitForSameNamedProcesses(string path)
        {
            string name;
            try { name = Path.GetFileNameWithoutExtension(path); } catch { return; }
            if (string.IsNullOrEmpty(name)) return;
            for (int i = 0; i < 43200; i++)          // 最长 6 小时，每 500ms 检查
            {
                bool alive = false;
                try
                {
                    foreach (var p in Process.GetProcessesByName(name))
                    {
                        try
                        {
                            if (string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)) { alive = true; }
                        }
                        catch { alive = true; }      // 拿不到路径时保守视为仍在运行
                        finally { p.Dispose(); }
                        if (alive) break;
                    }
                }
                catch { }
                if (!alive) return;
                System.Threading.Thread.Sleep(500);
            }
        }

        /// <summary>等待目标文件不再被独占（进程退出后句柄释放有延迟）</summary>
        static void WaitFileUnlocked(string path, int timeoutMs = 15000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { return; }
                }
                catch (FileNotFoundException) { return; }
                catch (DirectoryNotFoundException) { return; }
                catch { System.Threading.Thread.Sleep(200); }
            }
        }

        /// <summary>
        /// 普通文件专用：要求文件"连续多次可独占"才判定关联程序已真正关闭，
        /// 避免启动器中转进程退出后、关联程序尚未加锁的竞态窗口导致误封。
        /// </summary>
        static void WaitFileUnlockedStable(string path, int timeoutMs = 12 * 60 * 60 * 1000)
        {
            const int needStable = 3;        // 连续 3 次探测通过
            const int probeGapMs = 400;      // 探测间隔
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int stable = 0;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                bool free = false;
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { free = true; }
                }
                catch (FileNotFoundException) { return; }
                catch (DirectoryNotFoundException) { return; }
                catch { }
                stable = free ? stable + 1 : 0;
                if (stable >= needStable) return;
                System.Threading.Thread.Sleep(probeGapMs);
            }
        }

        static void TryRestoreStub(string path, string pending)
        {
            var stub = StubTemplatePath;
            if (File.Exists(stub)) File.Copy(stub, path, true);
            try { File.Delete(pending); } catch { }
        }

        // 流式还原（密码错/损坏抛 CryptographicException）
        static void RestoreTo(TideKeys keys, string vaultPath, string targetPath, Action<long, long> progress)
        {
            var tmp = targetPath + ".tideunlock.tmp";
            try
            {
                TideVault.OpenFile(keys, vaultPath, tmp, progress);
                if (File.Exists(targetPath)) File.Delete(targetPath);
                File.Move(tmp, targetPath);
                tmp = null;   // 移动成功，tmp 已不存在
            }
            finally
            {
                // 关键：解密产物是明文。任何中途失败（封印损坏/磁盘满/被占用）都必须
                // 抹掉残留的临时明文，绝不允许它留在磁盘上。
                if (tmp != null)
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        // 流式重新封印（原位内容 → 覆盖 vault）
        static void Reseed(TideKeys keys, string path, string vaultPath, Action<long, long> progress)
        {
            var tmp = vaultPath + ".sealing.tmp";
            try
            {
                TideVault.SealFile(keys, path, tmp, progress);
                if (File.Exists(vaultPath)) File.Replace(tmp, vaultPath, null);   // 原子替换，避免"旧封印已删、新封印没写进去"
                else File.Move(tmp, vaultPath);
                tmp = null;
            }
            catch (PlatformNotSupportedException) { File.Copy(tmp, vaultPath, true); }
            catch (IOException) { File.Copy(tmp, vaultPath, true); }
            finally
            {
                if (tmp != null) try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
            Integrity.WriteMarker(vaultPath);
        }

        /// <summary>当前文件是否就是看门程序（用于判断"解锁中/真丢失"）</summary>
        public static bool IsStubAt(string path)
        {
            try
            {
                var stub = StubTemplatePath;
                if (!File.Exists(path) || !File.Exists(stub)) return false;
                return new FileInfo(path).Length == new FileInfo(stub).Length;
            }
            catch { return false; }
        }

        // ================= 移除锁定（彻底解锁） =================
        public static void RemoveLock(string path, string password, Action<long, long> progress = null)
        {
            var vaultPath = TideVault.ExistingVault(path);
            if (vaultPath == null) throw new InvalidOperationException("封印文件不存在");

            var keys = TideCore.LockKeys(password);
            // 先验证密码（解封前）
            if (!TideVault.TryVerifyFile(keys, vaultPath)) throw new CryptographicException("密码不正确或封印损坏");

            RestoreTo(keys, vaultPath, path, progress);
            File.Delete(vaultPath);
            Integrity.DeleteMarker(vaultPath);
            try { File.Delete(path + PendingExt); } catch { }
            try { File.Delete(path + HintExt); } catch { }
        }

        // ================= 更改密码（流式，兼容旧格式并升级为 TLF2） =================
        public static void ChangePassword(string path, string oldPassword, string newPassword, string newHint, bool keepOldHint, Action<long, long> progress = null)
        {
            var vaultPath = TideVault.ExistingVault(path);
            if (vaultPath == null) throw new InvalidOperationException("封印文件不存在");
            var keysOld = TideCore.LockKeys(oldPassword);
            if (!TideVault.TryVerifyFile(keysOld, vaultPath)) throw new CryptographicException("旧密码不正确");

            var keysNew = TideCore.LockKeys(newPassword);
            var tmpUnlock = path + ".tideunlock.tmp";
            var tmpVault = vaultPath + ".sealing.tmp";
            long half = Math.Max(1, TideVault.ReadMeta(vaultPath).OrigLen);
            Action<long, long> pOpen = progress == null ? null : (d, t) => progress(d, half * 2);
            Action<long, long> pSeal = progress == null ? null : (d, t) => progress(half + d, half * 2);
            try
            {
                TideVault.OpenFile(keysOld, vaultPath, tmpUnlock, pOpen);
                TideVault.SealFile(keysNew, tmpUnlock, tmpVault, pSeal);
                if (File.Exists(vaultPath)) File.Delete(vaultPath);
                File.Move(tmpVault, vaultPath);
            }
            finally
            {
                try { if (File.Exists(tmpUnlock)) File.Delete(tmpUnlock); } catch { }
                try { if (File.Exists(tmpVault)) File.Delete(tmpVault); } catch { }
            }
            // 旧后缀 .tidevault → 顺手升级为 .TideLock
            try
            {
                var newPath = path + TideVault.VaultExt;
                if (!vaultPath.Equals(newPath, StringComparison.OrdinalIgnoreCase))
                {
                    File.Move(vaultPath, newPath);
                    vaultPath = newPath;
                }
            }
            catch { }
            Integrity.WriteMarker(vaultPath);
            if (!keepOldHint) WriteHint(path, newHint);
        }

        // ================= 残留修复 =================
        /// <summary>EXE 看门残留：把看门放回原位；普通文件残留：原文件已在但封印还在 → 提示处理不了（无密码）</summary>
        public static int RepairPending(IEnumerable<string> paths)
        {
            int n = 0;
            foreach (var path in paths)
            {
                try
                {
                    var pending = path + PendingExt;
                    if (!File.Exists(pending) || TideVault.ExistingVault(path) == null) continue;
                    if (File.Exists(path) && IsExeKind(path))
                    {
                        File.Copy(pending, path, true);
                        File.Delete(pending);
                        n++;
                    }
                    // 普通文件的 pending（关联程序无法监视的场景）：留给用户手动处理
                }
                catch { }
            }
            return n;
        }

        // ================= 状态检测 =================
        public enum GuardState { Locked, Unprotected, Missing }

        public static bool IsLocked(string path) => TideVault.ExistingVault(path) != null;

        public static string VaultOf(string path) => TideVault.ExistingVault(path);

        public static GuardState GetState(string path)
        {
            bool vault = TideVault.ExistingVault(path) != null;
            bool present = File.Exists(path);
            bool isExe = IsExeKind(path);

            if (vault && isExe)
            {
                if (present) return GuardState.Locked;          // 看门在位
                if (File.Exists(path + PendingExt)) return GuardState.Unprotected;   // 解锁运行中
                return GuardState.Unprotected;                    // 中断残留：有封印无看门
            }
            if (vault && !isExe)
            {
                if (!present) return GuardState.Locked;           // 文件封在封印里
                if (File.Exists(path + PendingExt)) return GuardState.Unprotected;   // 解锁查看中
                return GuardState.Unprotected;                    // 异常：文件与封印并存
            }
            return GuardState.Missing;
        }

        /// <summary>看门程序指纹（只对 EXE 锁定项有意义）</summary>
        public static string StubHashOf(string path)
        {
            try { return File.Exists(path) && IsExeKind(path) ? Integrity.HashFile(path) : null; }
            catch { return null; }
        }

        /// <summary>把看门程序放回原位（被替换/删除时用模板覆盖）</summary>
        public static bool RestoreStub(string path)
        {
            try
            {
                var stub = StubTemplatePath;
                if (!File.Exists(stub)) return false;
                File.Copy(stub, path, true);
                return true;
            }
            catch { return false; }
        }
    }
}
