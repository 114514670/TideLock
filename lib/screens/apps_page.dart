// 应用页：高密度 Material You 布局
// 顶部紧凑搜索 + 保护概览渐变横幅 + 紧凑列表 + 交错入场动画

import 'package:flutter/material.dart';
import 'package:tide_lock/data/lock_store.dart';
import 'package:tide_lock/core/tide_service.dart';
import 'package:tide_lock/theme.dart';
import 'package:tide_lock/widgets/motion.dart';
import 'package:tide_lock/widgets/tide_logo.dart';

class AppsPage extends StatefulWidget {
  final LockDb db;
  final Future<void> Function() onChanged;
  const AppsPage({super.key, required this.db, required this.onChanged});

  @override
  State<AppsPage> createState() => _AppsPageState();
}

class _AppsPageState extends State<AppsPage> {
  final _search = TextEditingController();
  String _query = '';

  @override
  void dispose() {
    _search.dispose();
    super.dispose();
  }

  List<LockEntry> get _filtered {
    if (_query.isEmpty) return widget.db.apps;
    return widget.db.apps
        .where((a) =>
            a.name.toLowerCase().contains(_query.toLowerCase()) ||
            a.exePath.toLowerCase().contains(_query.toLowerCase()))
        .toList();
  }

  void _addDemo() {
    final demo = [
      {'name': '微信', 'path': r'C:\Program Files\Tencent\WeChat\WeChat.exe'},
      {'name': 'Chrome', 'path': r'C:\Program Files\Google\Chrome\Application\chrome.exe'},
      {'name': '私人相册', 'path': r'C:\Users\Public\Pictures\私人相册'},
    ];
    for (final d in demo) {
      widget.db.apps.add(LockEntry(
        exePath: d['path']!,
        name: d['name']!,
        hint: '演示条目',
      ));
    }
    setState(() {});
    widget.onChanged();
  }

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final items = _filtered;

    return Scaffold(
      backgroundColor: Colors.transparent,
      body: SafeArea(
        bottom: false,
        child: CustomScrollView(
          physics: const BouncingScrollPhysics(),
          slivers: [
            // 顶部栏：标题 + 添加按钮（紧凑）
            SliverToBoxAdapter(
              child: Padding(
                padding: const EdgeInsets.fromLTRB(20, 18, 16, 12),
                child: Row(
                  children: [
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text('TideLock',
                              style: TextStyle(
                                  fontSize: 12,
                                  fontWeight: FontWeight.w700,
                                  color: cs.primary,
                                  letterSpacing: 0.6)),
                          Text('受保护的应用',
                              style: Theme.of(context).textTheme.headlineSmall?.copyWith(
                                    fontWeight: FontWeight.w600,
                                  )),
                        ],
                      ),
                    ),
                    Motion.pressable(
                      onTap: _addDemo,
                      child: Container(
                        padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
                        decoration: BoxDecoration(
                          color: cs.primaryContainer,
                          borderRadius: BorderRadius.circular(20),
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Icon(Icons.add_rounded, size: 18, color: cs.onPrimaryContainer),
                            const SizedBox(width: 4),
                            Text('添加', style: TextStyle(
                              fontWeight: FontWeight.w600,
                              color: cs.onPrimaryContainer,
                            )),
                          ],
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ),

            // 搜索条（Material 3 药丸）
            SliverToBoxAdapter(
              child: Padding(
                padding: const EdgeInsets.fromLTRB(20, 0, 20, 16),
                child: TextField(
                  controller: _search,
                  onChanged: (v) => setState(() => _query = v),
                  decoration: InputDecoration(
                    hintText: '搜索应用或路径…',
                    prefixIcon: const Icon(Icons.search_rounded),
                    suffixIcon: _query.isNotEmpty
                        ? IconButton(
                            icon: const Icon(Icons.close_rounded),
                            onPressed: () {
                              _search.clear();
                              setState(() => _query = '');
                            },
                          )
                        : null,
                    filled: true,
                    fillColor: AppTheme.surfaceLow(cs),
                    contentPadding: const EdgeInsets.symmetric(vertical: 12),
                  ),
                ),
              ),
            ),

            // 保护概览渐变横幅（视觉重心 + 信息密度）
            SliverToBoxAdapter(
              child: Padding(
                padding: const EdgeInsets.fromLTRB(20, 0, 20, 18),
                child: Motion.popIn(
                  child: _OverviewBanner(
                    count: widget.db.apps.length,
                    backend: TideService.backend,
                  ),
                ),
              ),
            ),

            // 分组标题
            if (items.isNotEmpty)
              SliverToBoxAdapter(
                child: Padding(
                  padding: const EdgeInsets.fromLTRB(22, 0, 20, 10),
                  child: Row(
                    children: [
                      Text('已锁定', style: Theme.of(context).textTheme.labelLarge?.copyWith(
                        color: cs.onSurfaceVariant, fontWeight: FontWeight.w600)),
                      const SizedBox(width: 8),
                      Container(
                        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                        decoration: BoxDecoration(
                          color: cs.secondaryContainer,
                          borderRadius: BorderRadius.circular(10),
                        ),
                        child: Text('${items.length}',
                            style: TextStyle(fontSize: 11, fontWeight: FontWeight.w700,
                                color: cs.onSecondaryContainer)),
                      ),
                    ],
                  ),
                ),
              ),

            // 紧凑列表（交错入场）
            if (items.isEmpty)
              SliverToBoxAdapter(
                child: Padding(
                  padding: const EdgeInsets.fromLTRB(20, 26, 20, 0),
                  child: Motion.popIn(
                    child: Container(
                      padding: const EdgeInsets.all(24),
                      decoration: BoxDecoration(
                        color: AppTheme.surfaceLow(cs),
                        borderRadius: BorderRadius.circular(24),
                      ),
                      child: Column(
                        children: [
                          Icon(Icons.shield_outlined, size: 38, color: cs.primary),
                          const SizedBox(height: 10),
                          Text('暂无受保护项', style: Theme.of(context).textTheme.titleMedium),
                          const SizedBox(height: 6),
                          Text('点击右上角「添加」开始保护你的应用与文件',
                              style: TextStyle(fontSize: 12, color: cs.onSurfaceVariant)),
                        ],
                      ),
                    ),
                  ),
                ),
              )
            else
              SliverList(
                delegate: SliverChildBuilderDelegate(
                  (context, i) => Motion.staggerIn(
                    index: i,
                    child: Padding(
                      padding: EdgeInsets.fromLTRB(20, 0, 20, i == items.length - 1 ? 0 : 8),
                      child: _AppTile(
                        entry: items[i],
                        onRemove: () async {
                          setState(() => widget.db.apps.remove(items[i]));
                          await widget.onChanged();
                        },
                      ),
                    ),
                  ),
                  childCount: items.length,
                ),
              ),

            // 底部留白：给悬浮胶囊 + 渐变让位
            const SliverToBoxAdapter(child: SizedBox(height: 130)),
          ],
        ),
      ),
    );
  }
}

class _OverviewBanner extends StatelessWidget {
  final int count;
  final String backend;
  const _OverviewBanner({required this.count, required this.backend});

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Container(
      padding: const EdgeInsets.all(20),
      decoration: BoxDecoration(
        borderRadius: BorderRadius.circular(26),
        gradient: LinearGradient(
          colors: [cs.primaryContainer, cs.secondaryContainer],
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
        ),
      ),
      child: Row(
        children: [
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Icon(Icons.verified_user_rounded, size: 16, color: cs.onPrimaryContainer),
                    const SizedBox(width: 6),
                    Text('保护状态', style: TextStyle(
                      fontSize: 12, fontWeight: FontWeight.w600,
                      color: cs.onPrimaryContainer.withOpacity(0.8))),
                  ],
                ),
                const SizedBox(height: 8),
                Row(
                  crossAxisAlignment: CrossAxisAlignment.baseline,
                  textBaseline: TextBaseline.alphabetic,
                  children: [
                    Motion.countText(count, style: TextStyle(
                      fontSize: 36, fontWeight: FontWeight.w700,
                      color: cs.onPrimaryContainer, height: 1)),
                    const SizedBox(width: 6),
                    Text('项已加密', style: TextStyle(
                      fontSize: 13, color: cs.onPrimaryContainer.withOpacity(0.85))),
                  ],
                ),
                const SizedBox(height: 8),
                Text('AES-256-GCM ×2 · $backend',
                    style: TextStyle(fontSize: 10.5, color: cs.onPrimaryContainer.withOpacity(0.7))),
              ],
            ),
          ),
          Container(
            width: 72,
            height: 72,
            decoration: BoxDecoration(
              color: cs.onPrimaryContainer.withOpacity(0.08),
              borderRadius: BorderRadius.circular(22),
            ),
            child: TideLogo(size: 42,
                color: cs.onPrimaryContainer.withOpacity(0.75)),
          ),
        ],
      ),
    );
  }
}

class _AppTile extends StatelessWidget {
  final LockEntry entry;
  final VoidCallback onRemove;
  const _AppTile({required this.entry, required this.onRemove});

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Container(
      decoration: BoxDecoration(
        color: AppTheme.surfaceLow(cs),
        borderRadius: BorderRadius.circular(20),
      ),
      child: InkWell(
        borderRadius: BorderRadius.circular(20),
        // 去除鼠标悬停光感
        hoverColor: Colors.transparent,
        splashColor: Colors.transparent,
        highlightColor: Colors.transparent,
        overlayColor: WidgetStateProperty.all(Colors.transparent),
        onTap: () {},
        child: Padding(
          padding: const EdgeInsets.fromLTRB(12, 11, 8, 11),
          child: Row(
            children: [
              Container(
                width: 44,
                height: 44,
                decoration: BoxDecoration(
                  color: cs.secondaryContainer,
                  borderRadius: BorderRadius.circular(14),
                ),
                child: Icon(_iconFor(entry.name), size: 22, color: cs.onSecondaryContainer),
              ),
              const SizedBox(width: 12),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(entry.name,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: Theme.of(context).textTheme.titleSmall?.copyWith(
                              fontWeight: FontWeight.w600)),
                    const SizedBox(height: 3),
                    Text(entry.exePath,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: TextStyle(fontSize: 11, color: cs.onSurfaceVariant)),
                  ],
                ),
              ),
              const SizedBox(width: 8),
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
                decoration: BoxDecoration(
                  color: cs.tertiaryContainer,
                  borderRadius: BorderRadius.circular(10),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(Icons.lock_rounded, size: 11, color: cs.onTertiaryContainer),
                    const SizedBox(width: 3),
                    Text('已锁', style: TextStyle(
                      fontSize: 10, fontWeight: FontWeight.w600,
                      color: cs.onTertiaryContainer)),
                  ],
                ),
              ),
              IconButton(
                visualDensity: VisualDensity.compact,
                icon: Icon(Icons.more_vert_rounded, size: 18, color: cs.onSurfaceVariant),
                tooltip: '移除保护',
                onPressed: onRemove,
              ),
            ],
          ),
        ),
      ),
    );
  }

  IconData _iconFor(String name) {
    if (name.contains('微信')) return Icons.chat_bubble_rounded;
    if (name.contains('Chrome')) return Icons.language_rounded;
    if (name.contains('相册') || name.contains('照片')) return Icons.photo_library_rounded;
    if (name.endsWith('.exe')) return Icons.desktop_windows_rounded;
    return Icons.folder_rounded;
  }
}
