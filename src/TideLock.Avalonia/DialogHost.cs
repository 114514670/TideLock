// ============================================================
//  DialogHost —— 统一弹出层（密码 / 消息 / 管理 / 修改主密码）
//  · 非阻塞式模态：自绘 owner 禁用，绝不让平台模态循环把界面"锁死"
//  · 一律置顶 + 激活，避免弹窗跑到主窗口后面被误认为卡死
//  · 任何异常 / 关闭 / 超时都会恢复 owner，界面永不卡在禁用状态
// ============================================================
using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace TideLock
{
    public static class DialogHost
    {
        /// <summary>在 UI 线程弹出对话框并等待关闭；result 提供该对话框的"确认"结果。</summary>
        public static async Task<bool> ShowAsync(Window dlg, Window owner, Func<bool> result)
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                // 非 UI 线程调用：交回 UI 线程，绝不直接创建窗口（否则整进程崩溃）
                Dispatcher.UIThread.Post(() => _ = ShowAsync(dlg, owner, result));
                return false;
            }

            owner ??= App.ActiveWindow;
            bool ownerVisible = owner != null && owner.IsVisible;
            bool disableOwner = ownerVisible && owner.IsEnabled;

            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            dlg.Closed += (_, _) => tcs.TrySetResult(null);

            // 看门狗：万一窗口因显卡/合成器异常没真正显示，4 秒后强制结束等待，避免界面被禁用卡死
            var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            watchdog.Tick += (_, _) =>
            {
                watchdog.Stop();
                if (dlg.IsVisible) return;
                App.LogError("Dialog", new InvalidOperationException("对话框未能显示：" + dlg.GetType().Name));
                try { dlg.Close(); } catch { }
                tcs.TrySetResult(null);
            };

            try
            {
                dlg.Topmost = true;
                if (ownerVisible) { dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner; dlg.Show(owner); }
                else { dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen; dlg.Show(); }
                dlg.Activate();
                Motion.Enter(dlg, 0, 8, 0.96, 180);      // 弹层：淡入 + 轻微放大
                if (disableOwner) owner.IsEnabled = false;
                watchdog.Start();
                await tcs.Task;
                return result != null && result();
            }
            catch (Exception ex)
            {
                App.LogError("Dialog", ex);
                try { dlg.Close(); } catch { }
                return false;
            }
            finally
            {
                watchdog.Stop();
                if (disableOwner)
                {
                    try { owner.IsEnabled = true; owner.Activate(); } catch { }
                }
            }
        }

        /// <summary>点击是否落在按钮内（避免拖拽逻辑抢走按钮点击）</summary>
        public static bool InsideButton(object src)
        {
            for (var v = src as Avalonia.Visual; v != null; v = v.GetVisualParent())
                if (v is Button) return true;
            return false;
        }

        /// <summary>提示框 / 进度框等不需要 owner 禁用时使用（仅置顶激活）</summary>
        public static void ShowTopmost(Window w, Window owner)
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => ShowTopmost(w, owner));
                return;
            }
            try
            {
                w.Topmost = true;
                if (owner != null && owner.IsVisible) { w.WindowStartupLocation = WindowStartupLocation.CenterOwner; w.Show(owner); }
                else { w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.Show(); }
                w.Activate();
            }
            catch (Exception ex)
            {
                App.LogError("DialogShow", ex);
                try { w.Close(); } catch { }
            }
        }
    }
}
