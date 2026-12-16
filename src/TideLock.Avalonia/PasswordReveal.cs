// ============================================================
//  PasswordReveal —— 密码框「显示 / 隐藏」轻量辅助
//  用法：在窗口构造函数里对密码框调用 PasswordReveal.Attach(Pw1);
//  行为：双击密码框，或单击右侧 44px 区域 → 切换明文/密文；
//        鼠标移到右侧区域时光标变为手型，配合 ToolTip 提示。
//  纯事件实现，不依赖父容器类型，稳定可靠。
// ============================================================
using Avalonia.Controls;
using Avalonia.Input;

namespace TideLock
{
    public static class PasswordReveal
    {
        const char Hidden = '\u25CF';   // ●
        const double HotZone = 44;      // 右侧可点击切换的宽度

        public static void Attach(TextBox box)
        {
            if (box == null) return;

            ToolTip.SetTip(box, "双击或点击右侧可显示/隐藏密码");

            box.DoubleTapped += (_, e) =>
            {
                if (box.IsReadOnly) return;
                Toggle(box);
                e.Handled = true;
            };

            box.PointerMoved += (_, e) =>
            {
                if (box.IsReadOnly) return;
                bool hot = e.GetPosition(box).X >= box.Bounds.Width - HotZone;
                box.Cursor = new Cursor(hot ? StandardCursorType.Hand : StandardCursorType.Ibeam);
            };

            box.PointerPressed += (_, e) =>
            {
                if (box.IsReadOnly) return;
                if (!e.GetCurrentPoint(box).Properties.IsLeftButtonPressed) return;
                if (e.GetPosition(box).X < box.Bounds.Width - HotZone) return;
                Toggle(box);
                e.Handled = true;
            };
        }

        static void Toggle(TextBox box)
        {
            // PasswordChar == '\0' 表示明文显示；否则为遮蔽字符。
            box.PasswordChar = box.PasswordChar == '\0' ? Hidden : '\0';
        }
    }
}
