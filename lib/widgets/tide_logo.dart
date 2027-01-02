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
    return SizedBox(
      width: size,
      height: size,
      child: CustomPaint(
        painter: _ThreeWavePainter(color: color, strokeWidth: strokeWidth),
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
    final double amp = h * 0.055;      // 波幅
    final double left = w * 0.10;
    final double right = w * 0.90;
    final double span = right - left;

    for (int i = 0; i < 3; i++) {
      final double cy = h * (0.29 + i * 0.21);
      final path = Path();
      // 用两段 S 形三次贝塞尔构成一条平滑波浪
      path.moveTo(left, cy);
      path.cubicTo(
        left + span * 0.16, cy - amp * 2.0,
        left + span * 0.34, cy - amp * 2.0,
        left + span * 0.50, cy,
      );
      path.cubicTo(
        left + span * 0.66, cy + amp * 2.0,
        left + span * 0.84, cy + amp * 2.0,
        right, cy,
      );
      canvas.drawPath(path, paint);
    }
  }

  @override
  bool shouldRepaint(covariant _ThreeWavePainter old) =>
      old.color != color || old.strokeWidth != strokeWidth;
}
