// 悬浮胶囊导航栏 —— Material You 现代三段式导航
// 特点：底部居中悬浮药丸、滑动指示胶囊、图标弹性反馈、分层阴影。

import 'package:flutter/material.dart';

class NavItem {
  final IconData icon;
  final IconData selectedIcon;
  final String label;
  const NavItem(this.icon, this.selectedIcon, this.label);
}

class FloatingNavBar extends StatelessWidget {
  final int selected;
  final List<NavItem> items;
  final ValueChanged<int> onTap;
  final double width;

  const FloatingNavBar({
    super.key,
    required this.selected,
    required this.items,
    required this.onTap,
    this.width = 312,
  });

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    const double pad = 8;
    const double h = 68;
    final itemW = (width - pad * 2) / items.length;

    return Container(
      width: width,
      height: h,
      decoration: BoxDecoration(
        // 半透明表面 + 柔和阴影，营造悬浮层次
        color: cs.surface.withOpacity(0.94),
        borderRadius: BorderRadius.circular(36),
        boxShadow: [
          BoxShadow(
            color: cs.shadow.withOpacity(0.14),
            blurRadius: 28,
            offset: const Offset(0, 10),
          ),
          BoxShadow(
            color: cs.shadow.withOpacity(0.06),
            blurRadius: 8,
            offset: const Offset(0, 2),
          ),
        ],
      ),
      child: Stack(
        children: [
          // 滑动药丸指示器（弹性曲线）
          AnimatedPositioned(
            duration: const Duration(milliseconds: 240),
            curve: Curves.easeOutBack,
            left: pad + selected * itemW,
            top: 6,
            bottom: 6,
            width: itemW,
            child: Container(
              decoration: BoxDecoration(
                color: cs.secondaryContainer,
                borderRadius: BorderRadius.circular(32),
              ),
            ),
          ),
          // 三个导航项
          Row(
            children: List.generate(items.length, (i) {
              final it = items[i];
              final active = i == selected;
              return SizedBox(
                width: itemW,
                height: h,
                child: Material(
                  color: Colors.transparent,
                  child: InkWell(
                    borderRadius: BorderRadius.circular(32),
                    // 去除鼠标悬停光感与点击水波，保留图标缩放反馈
                    hoverColor: Colors.transparent,
                    splashColor: Colors.transparent,
                    highlightColor: Colors.transparent,
                    overlayColor: WidgetStateProperty.all(Colors.transparent),
                    mouseCursor: SystemMouseCursors.click,
                    onTap: () => onTap(i),
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        // 图标弹性缩放 + 切换动画
                        AnimatedScale(
                          scale: active ? 1.12 : 1.0,
                          duration: const Duration(milliseconds: 220),
                          curve: Curves.easeOutBack,
                          child: AnimatedSwitcher(
                            duration: const Duration(milliseconds: 240),
                            switchInCurve: Curves.easeOutBack,
                            transitionBuilder: (child, anim) => ScaleTransition(scale: anim, child: child),
                            child: Icon(
                              active ? it.selectedIcon : it.icon,
                              key: ValueKey(active),
                              size: 23,
                              color: active ? cs.onSecondaryContainer : cs.onSurfaceVariant,
                            ),
                          ),
                        ),
                        const SizedBox(height: 3),
                        AnimatedDefaultTextStyle(
                          duration: const Duration(milliseconds: 240),
                          style: TextStyle(
                            fontSize: 10.5,
                            fontWeight: active ? FontWeight.w600 : FontWeight.w500,
                            color: active ? cs.onSecondaryContainer : cs.onSurfaceVariant,
                          ),
                          child: Text(it.label),
                        ),
                      ],
                    ),
                  ),
                ),
              );
            }),
          ),
        ],
      ),
    );
  }
}
