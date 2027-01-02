// 主壳：全屏内容 + 底部渐变 scrim + 悬浮胶囊导航栏
// 切页用常驻 IndexedStack：瞬时响应、保持各页滚动/状态、无重叠渲染开销。

import 'package:flutter/material.dart';
import 'package:tide_lock/data/lock_store.dart';
import 'package:tide_lock/widgets/floating_nav_bar.dart';
import 'apps_page.dart';
import 'settings_page.dart';
import 'about_page.dart';

class HomeShell extends StatefulWidget {
  final LockDb db;
  final String masterPassword;
  const HomeShell({super.key, required this.db, required this.masterPassword});

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  int _index = 0;
  late LockDb _db;
  late List<Widget> _pages;

  @override
  void initState() {
    super.initState();
    _db = widget.db;
    _buildPages();
  }

  void _buildPages() {
    _pages = [
      AppsPage(db: _db, onChanged: saveDb),
      SettingsPage(masterPassword: widget.masterPassword, onChanged: () => setState(() {})),
      const AboutPage(),
    ];
  }

  Future<void> saveDb() async {
    await LockStore.save(widget.masterPassword, _db);
  }

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final bg = cs.surface;

    return Scaffold(
      extendBody: true,
      body: Stack(
        children: [
          // 常驻页面栈：切页 0 等待、不销毁状态
          Positioned.fill(child: IndexedStack(index: _index, children: _pages)),

          // 底部向上的柔和渐变 scrim（带极淡品牌色调）
          Positioned(
            left: 0,
            right: 0,
            bottom: 0,
            height: 168,
            child: IgnorePointer(
              child: DecoratedBox(
                decoration: BoxDecoration(
                  gradient: LinearGradient(
                    begin: Alignment.topCenter,
                    end: Alignment.bottomCenter,
                    colors: [
                      bg.withOpacity(0.0),
                      Color.alphaBlend(cs.primaryContainer.withOpacity(0.18), bg).withOpacity(0.55),
                      bg.withOpacity(0.94),
                      bg,
                    ],
                    stops: const [0.0, 0.38, 0.78, 1.0],
                  ),
                ),
              ),
            ),
          ),

          // 底部居中悬浮胶囊导航栏
          Positioned(
            left: 0,
            right: 0,
            bottom: 18,
            child: SafeArea(
              top: false,
              child: Center(
                child: FloatingNavBar(
                  selected: _index,
                  onTap: (i) => setState(() => _index = i),
                  items: const [
                    NavItem(Icons.grid_view_outlined, Icons.grid_view_rounded, '应用'),
                    NavItem(Icons.tune_outlined, Icons.tune, '设置'),
                    NavItem(Icons.info_outline, Icons.info, '关于'),
                  ],
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
