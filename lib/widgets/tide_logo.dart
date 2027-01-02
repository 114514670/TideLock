// TideLogo —— 潮汐应用锁品牌 LOGO（三条波浪）
// 零依赖、自适应颜色与尺寸，替代 Flutter 内置的四条波浪 Icons.waves_rounded。

import 'package:flutter/material.dart';

class TideLogo extends StatelessWidget {
  final double size;
  final Color color;
  final double strokeWidth;

  const TideLogo({
    super.key,
    required this.size,
    required this.color,
    this.strokeWidth = 3.2,
  });

  @override
  Widget build(BuildContext context) {
    // Center 会把父级的紧约束（如 Column.stretch 给的宽度）放宽，
    // 保证正方形尺寸不会被横向拉扁/拉宽。
    return Center(
      child: SizedBox(
        width: size,
        height: size,
        child: CustomPaint(
          painter: _ThreeWavePainter(color: color, strokeWidth: strokeWidth),
        ),
      ),
    );
  }
}

class _ThreeWavePainter extends CustomPainter {
  final Color color;
  final double strokeWidth;

  _ThreeWavePainter({required this.color, required this.strokeWidth});

  @override
  void paint(Canvas canvas, Size size) {
    final paint = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = strokeWidth
      ..strokeCap = StrokeCap.round
      ..strokeJoin = StrokeJoin.round;

    // 三条等距波浪，宽度随尺寸自适应
    final double w = size.width;
    final double h = size.height;
    final double amp = h * 0.08;      // 波幅（相对高度，保证缩放后比例一致）
    final double left = w * 0.10;
    final double right = w * 0.90;
    final double span = right - left;

    for (int i = 0; i < 3; i++) {
      final double cy = h * (0.26 + i * 0.24);
      final path = Path();
      // 用两段 S 形三次贝塞尔构成一条平滑波浪
      path.moveTo(left, cy);
      path.cubicTo(
        left + span * 0.16, cy - amp * 1.15,
        left + span * 0.34, cy - amp * 1.15,
        left + span * 0.50, cy,
      );
      path.cubicTo(
        left + span * 0.66, cy + amp * 1.15,
        left + span * 0.84, cy + amp * 1.15,
        right, cy,
      );
      canvas.drawPath(path, paint);
    }
  }

  @override
  bool shouldRepaint(covariant _ThreeWavePainter old) =>
      old.color != color || old.strokeWidth != strokeWidth;
}
