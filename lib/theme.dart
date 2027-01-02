// Material You 主题 —— Flutter 3.22.3 / Material 3
// 动态取色种子 + 浅/深/跟随系统 + 全局消除鼠标悬停光感 + ThemeData 缓存。

import 'package:flutter/material.dart';
import 'package:shared_preferences/shared_preferences.dart';

enum AppThemeMode { system, light, dark }

class AppTheme {
  static const _prefKey = 'theme_mode';
  static const _seedKey = 'theme_seed';
  static const Color brandSeed = Color(0xFF3B7DFF);

  /// 内存缓存主题偏好，避免每次启动/切换都走异步 SharedPreferences
  static AppThemeMode cachedMode = AppThemeMode.system;
  static Color cachedSeed = brandSeed;
  static bool _prefsLoaded = false;

  /// 一次性并行读取主题偏好（复用同一个 SharedPreferences 实例）
  static Future<void> loadPreferences() async {
    if (_prefsLoaded) return;
    final p = await SharedPreferences.getInstance();
    final v = p.getInt(_prefKey) ?? 0;
    final s = p.getInt(_seedKey);
    cachedMode = AppThemeMode.values[v.clamp(0, 2)];
    cachedSeed = s == null ? brandSeed : Color(s);
    _prefsLoaded = true;
  }

  static Future<void> saveMode(AppThemeMode m) async {
    cachedMode = m;
    final p = await SharedPreferences.getInstance();
    await p.setInt(_prefKey, m.index);
  }

  static Future<void> saveSeed(Color c) async {
    cachedSeed = c;
    final p = await SharedPreferences.getInstance();
    await p.setInt(_seedKey, c.value);
  }

  static Color surfaceLow(ColorScheme s) =>
      Color.alphaBlend(s.onSurface.withOpacity(0.04), s.surface);
  static Color surfaceMid(ColorScheme s) =>
      Color.alphaBlend(s.onSurface.withOpacity(0.08), s.surface);

  /// ThemeData 缓存：ColorScheme.fromSeed 有计算成本，按 (seed,brightness) 缓存
  static final Map<String, ThemeData> _cache = {};

  static ThemeData build(Color seed, Brightness brightness) {
    final key = '${seed.value}_${brightness.index}';
    final hit = _cache[key];
    if (hit != null) return hit;

    final scheme = ColorScheme.fromSeed(seedColor: seed, brightness: brightness);
    final data = ThemeData(
      useMaterial3: true,
      colorScheme: scheme,
      primaryColor: scheme.primary,
      scaffoldBackgroundColor: scheme.surface,

      // ===== 全局消除鼠标 hover 光感与点击水波 =====
      // 不去掉点击缩放/状态颜色变化，仅去掉鼠标悬停时的半透明高亮圆斑
      splashFactory: NoSplash.splashFactory,
      highlightColor: Colors.transparent,
      hoverColor: Colors.transparent,
      focusColor: Colors.transparent,
      splashColor: Colors.transparent,
      // ===== 结束 hover 光感 =====

      appBarTheme: AppBarTheme(
        centerTitle: false,
        elevation: 0,
        scrolledUnderElevation: 3,
        titleTextStyle: TextStyle(
          fontSize: 24,
          fontWeight: FontWeight.w500,
          color: scheme.onSurface,
        ),
        backgroundColor: scheme.surface,
      ),
      navigationBarTheme: NavigationBarThemeData(
        elevation: 3,
        backgroundColor: scheme.surface,
        indicatorColor: scheme.secondaryContainer,
        overlayColor: WidgetStateProperty.all(Colors.transparent),
        labelTextStyle: WidgetStateProperty.resolveWith((states) => TextStyle(
              fontSize: 12,
              fontWeight: states.contains(WidgetState.selected)
                  ? FontWeight.w600
                  : FontWeight.w400,
              color: states.contains(WidgetState.selected)
                  ? scheme.onSecondaryContainer
                  : scheme.onSurfaceVariant,
            )),
      ),
      // Chip / IconButton / ListTile 等控件的悬停叠加层一并消除
      chipTheme: ChipThemeData(
        backgroundColor: surfaceLow(scheme),
        selectedColor: scheme.secondaryContainer,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(20)),
      ),
      iconButtonTheme: IconButtonThemeData(
        style: IconButton.styleFrom(
          hoverColor: Colors.transparent,
          splashFactory: NoSplash.splashFactory,
          highlightColor: Colors.transparent,
        ),
      ),
      cardTheme: CardTheme(
        elevation: 0,
        color: surfaceLow(scheme),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(24)),
      ),
      elevatedButtonTheme: ElevatedButtonThemeData(
        style: ElevatedButton.styleFrom(
          shape: const StadiumBorder(),
          padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 14),
          backgroundColor: scheme.primary,
          foregroundColor: scheme.onPrimary,
          overlayColor: Colors.transparent,
        ),
      ),
      outlinedButtonTheme: OutlinedButtonThemeData(
        style: OutlinedButton.styleFrom(
          shape: const StadiumBorder(),
          padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 14),
          overlayColor: Colors.transparent,
        ),
      ),
      textButtonTheme: TextButtonThemeData(
        style: TextButton.styleFrom(
          overlayColor: Colors.transparent,
        ),
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: surfaceMid(scheme),
        contentPadding:
            const EdgeInsets.symmetric(horizontal: 20, vertical: 16),
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(20),
          borderSide: BorderSide.none,
        ),
        enabledBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(20),
          borderSide: BorderSide.none,
        ),
        focusedBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(20),
          borderSide: BorderSide(color: scheme.primary, width: 2),
        ),
      ),
      pageTransitionsTheme: const PageTransitionsTheme(
        builders: {
          TargetPlatform.linux: ZoomPageTransitionsBuilder(),
          TargetPlatform.windows: ZoomPageTransitionsBuilder(),
          TargetPlatform.android: ZoomPageTransitionsBuilder(),
        },
      ),
    );
    _cache[key] = data;
    return data;
  }
}

/// Material 越界回弹滚动手感
class BounceScrollBehavior extends ScrollBehavior {
  const BounceScrollBehavior();
  @override
  Widget buildOverscrollIndicator(BuildContext context, Widget child, ScrollableDetails details) {
    return GlowingOverscrollIndicator(
      axisDirection: details.direction,
      color: Theme.of(context).colorScheme.primary,
      child: child,
    );
  }
}
