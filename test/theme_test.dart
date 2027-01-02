import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:tide_lock/theme.dart';

void main() {
  test('Material You 动态取色 - 不同种子生成不同色阶', () {
    final blue = AppTheme.build(const Color(0xFF3B7DFF), Brightness.light);
    final purple = AppTheme.build(const Color(0xFF6750A4), Brightness.light);
    final green = AppTheme.build(const Color(0xFF4F6F52), Brightness.light);
    // useMaterial3 必须为 true
    expect(blue.useMaterial3, true);
    // 不同种子产生不同 primary
    expect(blue.colorScheme.primary, isNot(purple.colorScheme.primary));
    expect(purple.colorScheme.primary, isNot(green.colorScheme.primary));
    // 明暗主题 background 不同
    final dark = AppTheme.build(const Color(0xFF3B7DFF), Brightness.dark);
    expect(blue.colorScheme.surface, isNot(dark.colorScheme.surface));
  });
}
