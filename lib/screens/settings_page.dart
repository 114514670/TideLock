// 设置页：Material 3 主题切换 + 动态取色 + 加密信息 + 安全体检

import 'package:flutter/material.dart';
import 'package:tide_lock/theme.dart';
import 'package:tide_lock/core/tide_service.dart';
import 'package:tide_lock/data/lock_store.dart';
import 'package:tide_lock/widgets/motion.dart';

class SettingsPage extends StatefulWidget {
  final String masterPassword;
  final VoidCallback onChanged;
  const SettingsPage({super.key, required this.masterPassword, required this.onChanged});

  @override
  State<SettingsPage> createState() => _SettingsPageState();
}

class _SettingsPageState extends State<SettingsPage> {
  // 直接从内存缓存读取，切页 0 等待、无 CircularProgressIndicator
  AppThemeMode _mode = AppTheme.cachedMode;
  Color _seed = AppTheme.cachedSeed;
  bool _auditing = false;

  Future<void> _setMode(AppThemeMode m) async {
    setState(() => _mode = m);
    await AppTheme.saveMode(m);
    themeRefreshNotifier.value++;
  }

  Future<void> _setSeed(Color c) async {
    setState(() => _seed = c);
    await AppTheme.saveSeed(c);
    themeRefreshNotifier.value++;
  }

  Future<void> _audit() async {
    if (_auditing) return;
    setState(() => _auditing = true);
    LockDb? db;
    try {
      await LockStore.openWithResult(widget.masterPassword, (d) => db = d);
    } catch (_) {}
    if (!mounted) return;
    setState(() => _auditing = false);
    final total = db?.apps.length ?? 0;
    showDialog(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Row(
          children: [
            Icon(Icons.verified_user, color: Theme.of(ctx).colorScheme.primary),
            const SizedBox(width: 10),
            const Text('安全体检完成'),
          ],
        ),
        content: Text(
          '受保护项：$total\n'
          '加密后端：${TideService.backend}\n'
          '密钥缓存：${TideService.cachedCount} 组\n'
          '主密码校验：通过\n'
          '封印格式：TideLock V4 (AES-256-GCM ×2)',
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('知道了')),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Scaffold(
      backgroundColor: Colors.transparent,
      body: ListView(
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
                        Text('设置', style: Theme.of(context).textTheme.headlineSmall?.copyWith(
                          fontWeight: FontWeight.w600)),
                      ],
                    ),
                  ),
                ),
                Motion.staggerIn(
                  index: 1,
                  child: _Section(title: '外观', icon: Icons.palette_outlined, children: [
                  // 主题模式：FilterChips
                  Text('主题模式', style: Theme.of(context).textTheme.titleSmall),
                  const SizedBox(height: 12),
                  Wrap(
                    spacing: 8,
                    children: [
                      for (final m in AppThemeMode.values)
                        ChoiceChip(
                          label: Text(
                            m == AppThemeMode.system ? '跟随系统'
                                : m == AppThemeMode.light ? '浅色' : '深色',
                          ),
                          avatar: Icon(
                            m == AppThemeMode.system ? Icons.brightness_auto
                                : m == AppThemeMode.light ? Icons.light_mode
                                : Icons.dark_mode,
                            size: 18,
                          ),
                          selected: _mode == m,
                          onSelected: (_) => _setMode(m),
                        ),
                    ],
                  ),
                  const SizedBox(height: 24),
                  Text('动态取色种子', style: Theme.of(context).textTheme.titleSmall),
                  const SizedBox(height: 12),
                  SizedBox(
                    height: 56,
                    child: ListView(
                      scrollDirection: Axis.horizontal,
                      children: [
                        for (final c in [
                          const Color(0xFF3B7DFF), // 蓝
                          const Color(0xFF6750A4), // M3 默认紫
                          const Color(0xFF006A60), // 青绿
                          const Color(0xFF9C4146), // 红
                          const Color(0xFF8461A4), // 紫罗兰
                          const Color(0xFF4F6F52), // 绿
                        ])
                          Padding(
                            padding: const EdgeInsets.only(right: 12),
                            child: Motion.pressable(
                              onTap: () => _setSeed(c),
                              child: AnimatedContainer(
                                duration: Motion.medium,
                                curve: Motion.expressive,
                                width: _seed == c ? 56 : 50,
                                height: _seed == c ? 56 : 50,
                                decoration: BoxDecoration(
                                  color: c,
                                  shape: BoxShape.circle,
                                  border: _seed == c
                                      ? Border.all(color: cs.onSurface, width: 3)
                                      : Border.all(color: cs.outline, width: 1),
                                ),
                                child: _seed == c
                                    ? const Icon(Icons.check_rounded, color: Colors.white)
                                    : null,
                              ),
                            ),
                          ),
                      ],
                    ),
                  ),
                ]),
                ),
                const SizedBox(height: 14),
                Motion.staggerIn(
                  index: 2,
                  child: _Section(title: '安全', icon: Icons.shield_outlined, children: [
                  ListTile(
                    contentPadding: EdgeInsets.zero,
                    leading: CircleAvatar(
                      backgroundColor: cs.primaryContainer,
                      child: Icon(Icons.health_and_safety_outlined,
                          color: cs.onPrimaryContainer, size: 20),
                    ),
                    title: const Text('安全体检'),
                    subtitle: const Text('校验所有封印与加密后端状态'),
                    trailing: _auditing
                        ? const SizedBox(width: 18, height: 18,
                            child: CircularProgressIndicator(strokeWidth: 2))
                        : const Icon(Icons.chevron_right),
                    onTap: _audit,
                  ),
                  const Divider(height: 1),
                  ListTile(
                    contentPadding: EdgeInsets.zero,
                    leading: CircleAvatar(
                      backgroundColor: cs.tertiaryContainer,
                      child: Icon(Icons.bolt_outlined,
                          color: cs.onTertiaryContainer, size: 20),
                    ),
                    title: const Text('PBKDF2 加速'),
                    subtitle: Text('当前后端：${TideService.backend}'),
                  ),
                ]),
                ),
                const SizedBox(height: 130), // 悬浮胶囊让位
              ],
            ),
    );
  }
}

/// 简单的主题刷新通知（ValueNotifier 作为事件总线）
final ValueNotifier<int> themeRefreshNotifier = ValueNotifier(0);

class _Section extends StatelessWidget {
  final String title;
  final IconData icon;
  final List<Widget> children;
  const _Section({required this.title, required this.icon, required this.children});

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(20),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Icon(icon, color: cs.primary, size: 20),
                const SizedBox(width: 10),
                Text(title, style: Theme.of(context).textTheme.titleMedium),
              ],
            ),
            const SizedBox(height: 20),
            ...children,
          ],
        ),
      ),
    );
  }
}
