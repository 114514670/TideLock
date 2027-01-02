// 统一动效库 —— Material You 动效语言
// 统一的缓动曲线与时长，让全 App 的转场/入场/反馈有一致的手感。

import 'package:flutter/material.dart';

class Motion {
  // Material 3 标准缓动
  static const Curve standard = Curves.easeOutCubic;
  static const Curve decelerate = Curves.easeOut;
  static const Curve expressive = Curves.easeOutBack;

  // 压缩动效时长：保留 Material 手感，但Eliminate切页/入场的等待感
  static const Duration fast = Duration(milliseconds: 110);
  static const Duration medium = Duration(milliseconds: 180);
  static const Duration slow = Duration(milliseconds: 240);

  /// 页面切换：淡入 + 上滑 + 轻微缩放
  static Widget pageSwitch({
    required Widget child,
    required int index,
  }) =>
      AnimatedSwitcher(
        duration: slow,
        switchInCurve: decelerate,
        switchOutCurve: Curves.easeIn,
        transitionBuilder: (Widget child, Animation<double> anim) {
          final slide = Tween<Offset>(
            begin: const Offset(0, 0.03),
            end: Offset.zero,
          ).animate(CurvedAnimation(parent: anim, curve: decelerate));
          final scale = Tween<double>(begin: 0.985, end: 1.0).animate(anim);
          return FadeTransition(
            opacity: anim,
            child: SlideTransition(
              position: slide,
              child: ScaleTransition(scale: scale, child: child),
            ),
          );
        },
        child: KeyedSubtree(key: ValueKey<int>(index), child: child),
      );

  /// 交错入场：列表项依次淡入上滑（delay = index * 34ms）
  static Widget staggerIn({
    required Widget child,
    required int index,
    Duration? duration,
  }) {
    final delay = Duration(milliseconds: (index * 18).clamp(0, 130));
    return TweenAnimationBuilder<double>(
      tween: Tween(begin: 0.0, end: 1.0),
      duration: (duration ?? medium) + delay,
      curve: standard,
      builder: (context, t, child) => Opacity(
        opacity: t.clamp(0.0, 1.0),
        child: Transform.translate(
          offset: Offset(0, (1 - t) * 20),
          child: child,
        ),
      ),
      child: child,
    );
  }

  /// 数字滚动动画（从 0 平滑滚到目标值）
  static Widget countText(int value, {TextStyle? style}) =>
      TweenAnimationBuilder<double>(
        tween: Tween(begin: 0.0, end: value.toDouble()),
        duration: slow,
        curve: standard,
        builder: (_, v, __) => Text(v.round().toString(), style: style),
      );

  /// 入场弹出（品牌头图/空状态的柔和放大出现）
  static Widget popIn({required Widget child, Duration? duration}) =>
      TweenAnimationBuilder<double>(
        tween: Tween(begin: 0.92, end: 1.0),
        duration: duration ?? slow,
        curve: expressive,
        builder: (_, s, child) => Transform.scale(scale: s, child: child),
        child: child,
      );

  /// 悬浮抬升卡片：按下时轻微缩小，松开回弹
  static Widget pressable({required Widget child, required VoidCallback onTap}) =>
      _Pressable(onTap: onTap, child: child);
}

class _Pressable extends StatefulWidget {
  final Widget child;
  final VoidCallback onTap;
  const _Pressable({required this.child, required this.onTap});

  @override
  State<_Pressable> createState() => _PressableState();
}

class _PressableState extends State<_Pressable> {
  bool _down = false;
  @override
  Widget build(BuildContext context) => GestureDetector(
        onTapDown: (_) => setState(() => _down = true),
        onTapUp: (_) => setState(() => _down = false),
        onTapCancel: () => setState(() => _down = false),
        onTap: widget.onTap,
        child: AnimatedScale(
          scale: _down ? 0.97 : 1.0,
          duration: Motion.fast,
          curve: Motion.expressive,
          child: widget.child,
        ),
      );
}
