import 'package:flutter/material.dart';
import 'package:tide_lock/theme.dart';
import 'package:tide_lock/core/tide_service.dart';
import 'package:tide_lock/data/lock_store.dart';
import 'screens/home_shell.dart';
import 'screens/first_run.dart';
import 'screens/settings_page.dart' show themeRefreshNotifier;
import 'widgets/motion.dart';
import 'package:tide_lock/widgets/tide_logo.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  // 并行初始化：SharedPreferences 与主题偏好共享同一实例，
  // 合并为一次启动等待，消除启动时的 loading 闪屏。
  await Future.wait([
    LockStore.init(),
    AppTheme.loadPreferences(),
  ]);
  runApp(const TideLockApp());
}

class TideLockApp extends StatefulWidget {
  const TideLockApp({super.key});

  @override
  State<TideLockApp> createState() => _TideLockAppState();
}

class _TideLockAppState extends State<TideLockApp> {
  late AppThemeMode _mode;
  late Color _seed;

  @override
  void initState() {
    super.initState();
    // 已是内存缓存值，首帧即为最终主题，无异步等待/闪烁
    _mode = AppTheme.cachedMode;
    _seed = AppTheme.cachedSeed;
    themeRefreshNotifier.addListener(_onThemeRefresh);
  }

  void _onThemeRefresh() {
    if (!mounted) return;
    setState(() {
      _mode = AppTheme.cachedMode;
      _seed = AppTheme.cachedSeed;
    });
  }

  @override
  void dispose() {
    themeRefreshNotifier.removeListener(_onThemeRefresh);
    super.dispose();
  }

  ThemeMode get _themeMode {
    if (_mode == AppThemeMode.light) return ThemeMode.light;
    if (_mode == AppThemeMode.dark) return ThemeMode.dark;
    return ThemeMode.system;
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'TideLock · 潮汐应用锁',
      debugShowCheckedModeBanner: false,
      theme: AppTheme.build(_seed, Brightness.light),
      darkTheme: AppTheme.build(_seed, Brightness.dark),
      themeMode: _themeMode,
      builder: (context, child) => ScrollConfiguration(
        behavior: const BounceScrollBehavior(),
        child: child ?? const SizedBox.shrink(),
      ),
      // 首帧直接渲染真实页面，无 CircularProgressIndicator 等待
      home: LockStore.exists
          ? const UnlockGate()
          : FirstRun(onDone: _onThemeRefresh),
    );
  }
}

/// 启动解锁门：已设置主密码 → 输入主密码进入主界面
class UnlockGate extends StatefulWidget {
  const UnlockGate({super.key});

  @override
  State<UnlockGate> createState() => _UnlockGateState();
}

class _UnlockGateState extends State<UnlockGate> {
  final _pw = TextEditingController();
  bool _obscure = true;
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _pw.dispose();
    super.dispose();
  }

  Future<void> _unlock() async {
    if (_pw.text.isEmpty || _busy) return;
    setState(() { _busy = true; _error = null; });
    LockDb? db;
    StoreOpenResult result = StoreOpenResult.missing;
    try {
      result = await LockStore.openWithResult(_pw.text, (d) => db = d);
    } catch (_) {
      result = StoreOpenResult.corrupted;
    }
    if (!mounted) return;
    if (result != StoreOpenResult.ok || db == null) {
      setState(() {
        _busy = false;
        _error = result == StoreOpenResult.wrongPassword
            ? '主密码不正确'
            : result == StoreOpenResult.corrupted
                ? '锁定数据库已损坏，无法解密'
                : '未找到锁定数据库';
      });
      _pw.clear();
      return;
    }
    setState(() => _busy = false);
    if (!mounted) return;
    Navigator.of(context).pushReplacement(MaterialPageRoute(
      builder: (_) => HomeShell(db: db!, masterPassword: _pw.text),
    ));
  }

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Scaffold(
      body: Center(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(32),
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 420),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Motion.popIn(
                  child: Container(
                    padding: const EdgeInsets.all(20),
                    decoration: BoxDecoration(
                      color: cs.primaryContainer,
                      borderRadius: BorderRadius.circular(28),
                    ),
                    child: TideLogo(size: 56, color: cs.onPrimaryContainer),
                  ),
                ),
                const SizedBox(height: 28),
                Text('欢迎回来', style: Theme.of(context).textTheme.headlineMedium),
                const SizedBox(height: 8),
                Text('输入主密码以解锁 TideLock',
                    style: TextStyle(color: cs.onSurfaceVariant)),
                const SizedBox(height: 32),
                TextField(
                  controller: _pw,
                  obscureText: _obscure,
                  autofocus: true,
                  onSubmitted: (_) => _unlock(),
                  decoration: InputDecoration(
                    labelText: '主密码',
                    prefixIcon: const Icon(Icons.key_outlined),
                    suffixIcon: IconButton(
                      icon: Icon(_obscure ? Icons.visibility_outlined : Icons.visibility_off_outlined),
                      onPressed: () => setState(() => _obscure = !_obscure),
                    ),
                    errorText: _error,
                  ),
                ),
                const SizedBox(height: 24),
                SizedBox(
                  width: double.infinity,
                  child: ElevatedButton(
                    onPressed: _busy ? null : _unlock,
                    child: _busy
                        ? const SizedBox(height: 20, width: 20, child: CircularProgressIndicator(strokeWidth: 2))
                        : const Text('解锁'),
                  ),
                ),
                const SizedBox(height: 20),
                Text(
                  '加密后端：${TideService.backend}',
                  style: TextStyle(fontSize: 11, color: cs.onSurfaceVariant.withOpacity(0.6)),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
