// 关于页：Material You 品牌头图 + 交错入场信息卡

import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import 'package:tide_lock/core/tide_service.dart';
import 'package:tide_lock/widgets/motion.dart';
import 'package:tide_lock/widgets/tide_logo.dart';

class AboutPage extends StatelessWidget {
  const AboutPage({super.key});

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Scaffold(
      backgroundColor: Colors.transparent,
      body: SafeArea(
        bottom: false,
        child: ListView(
          physics: const BouncingScrollPhysics(),
          padding: const EdgeInsets.fromLTRB(20, 18, 20, 0),
          children: [
            Motion.staggerIn(
              index: 0,
              child: Padding(
                padding: const EdgeInsets.only(bottom: 18),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text('TideLock', style: TextStyle(
                      fontSize: 12, fontWeight: FontWeight.w700,
                      color: cs.primary, letterSpacing: 0.6)),
                    Text('关于', style: Theme.of(context).textTheme.headlineSmall?.copyWith(
                      fontWeight: FontWeight.w600)),
                  ],
                ),
              ),
            ),
            // 品牌头图：动态取色渐变 + 入场弹出
            Motion.staggerIn(
              index: 1,
              child: Motion.popIn(
                child: Container(
                  height: 150,
                  decoration: BoxDecoration(
                    borderRadius: BorderRadius.circular(28),
                    gradient: LinearGradient(
                      colors: [cs.primaryContainer, cs.secondaryContainer, cs.tertiaryContainer],
                      begin: Alignment.topLeft,
                      end: Alignment.bottomRight,
                    ),
                  ),
                  child: Center(
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        Container(
                          padding: const EdgeInsets.all(10),
                          decoration: BoxDecoration(
                            color: cs.onPrimaryContainer.withOpacity(0.08),
                            borderRadius: BorderRadius.circular(18),
                          ),
                          child: TideLogo(size: 40, color: cs.onPrimaryContainer),
                        ),
                        const SizedBox(height: 8),
                        Text('TideLock',
                            style: TextStyle(fontSize: 26, fontWeight: FontWeight.w700,
                                color: cs.onPrimaryContainer)),
                        Text('潮汐应用锁 · v6.1.0 (Flutter)',
                            style: TextStyle(fontSize: 12.5,
                                color: cs.onPrimaryContainer.withOpacity(0.8))),
                      ],
                    ),
                  ),
                ),
              ),
            ),
            const SizedBox(height: 12),
            Motion.staggerIn(
              index: 2,
              child: _infoCard(context, icon: Icons.lock_outline, title: '加密体系',
                  body: '潮汐算法 V4 · 双重 AES-256-GCM · PBKDF2 600,000 轮\n与桌面版封印格式字节级兼容，双向互通。'),
            ),
            const SizedBox(height: 8),
            Motion.staggerIn(
              index: 3,
              child: _infoCard(context, icon: Icons.bolt_outlined, title: '性能',
                  body: 'PBKDF2 后端：${TideService.backend}\n600k 轮派生从纯 Dart 的 ~1.8s 优化到硬件加速 ~130ms。'),
            ),
            const SizedBox(height: 8),
            Motion.staggerIn(
              index: 4,
              child: _infoCard(context, icon: Icons.palette_outlined, title: '设计',
                  body: 'Material You (Material 3) · 动态取色种子 · 悬浮胶囊导航 · 底部渐变 · 交错动效。'),
            ),
            const SizedBox(height: 24),
            const SizedBox(height: 10),
            // 小广告横幅：点击跳转 cyhnb.de5.net
            Motion.staggerIn(
              index: 5,
              child: const _AdBanner(url: 'https://cyhnb.de5.net', label: 'cyhnb.de5.net'),
            ),
            const SizedBox(height: 10),
            Center(
              child: Text('CYH与Hy4.1Flash制作',
                  style: TextStyle(
                      fontSize: 12.5,
                      fontWeight: FontWeight.w600,
                      color: cs.onSurfaceVariant.withOpacity(0.85))),
            ),
            const SizedBox(height: 4),
            Center(
              child: Text('Made with Flutter & Material You',
                  style: TextStyle(fontSize: 11, color: cs.onSurfaceVariant.withOpacity(0.55))),
            ),
            const SizedBox(height: 108), // 悬浮胶囊让位
          ],
        ),
      ),
    );
  }

  Widget _infoCard(BuildContext context,
      {required IconData icon, required String title, required String body}) {
    final cs = Theme.of(context).colorScheme;
    return Container(
      padding: const EdgeInsets.fromLTRB(14, 12, 14, 12),
      decoration: BoxDecoration(
        color: AppThemeSurface.low(cs),
        borderRadius: BorderRadius.circular(22),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Container(
            padding: const EdgeInsets.all(10),
            decoration: BoxDecoration(
              color: cs.secondaryContainer,
              borderRadius: BorderRadius.circular(14),
            ),
            child: Icon(icon, color: cs.onSecondaryContainer, size: 20),
          ),
          const SizedBox(width: 14),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(title, style: Theme.of(context).textTheme.titleSmall?.copyWith(
                  fontWeight: FontWeight.w600)),
                const SizedBox(height: 5),
                Text(body, style: TextStyle(fontSize: 12, color: cs.onSurfaceVariant, height: 1.5)),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

/// 小广告横幅：点击跳转外部网站
class _AdBanner extends StatelessWidget {
  final String url;
  final String label;
  const _AdBanner({required this.url, required this.label});

  Future<void> _open(BuildContext context) async {
    final uri = Uri.parse(url);
    try {
      if (await canLaunchUrl(uri)) {
        await launchUrl(uri, mode: LaunchMode.externalApplication);
        return;
      }
    } catch (_) {}
    if (!context.mounted) return;
    showDialog(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('打开链接'),
        content: SelectableText(url),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('关闭')),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Material(
      color: Colors.transparent,
      child: InkWell(
        onTap: () => _open(context),
        borderRadius: BorderRadius.circular(18),
        hoverColor: Colors.transparent,
        splashColor: Colors.transparent,
        highlightColor: Colors.transparent,
        overlayColor: WidgetStateProperty.all(Colors.transparent),
        mouseCursor: SystemMouseCursors.click,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
          decoration: BoxDecoration(
            color: Color.alphaBlend(cs.primary.withOpacity(0.06), cs.surface),
            borderRadius: BorderRadius.circular(18),
            border: Border.all(color: cs.primary.withOpacity(0.22), width: 1),
          ),
          child: Row(
            children: [
              // 文案整体靠左排版
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text('访问 $label', style: TextStyle(
                      fontSize: 12.5, fontWeight: FontWeight.w600, color: cs.primary)),
                    const SizedBox(height: 2),
                    Text('点击跳转 · 独立站点',
                        style: TextStyle(fontSize: 10.5, color: cs.onSurfaceVariant)),
                  ],
                ),
              ),
              // 跳转图标移到最右侧，替代原来的 '>'
              const SizedBox(width: 8),
              Icon(Icons.open_in_new_rounded, size: 16, color: cs.primary),
            ],
          ),
        ),
      ),
    );
  }
}

/// 轻量表面色辅助
class AppThemeSurface {
  static Color low(ColorScheme cs) =>
      Color.alphaBlend(cs.onSurface.withOpacity(0.04), cs.surface);
}
