// 首次运行：设置主密码（Material 3 大标题布局 + 强度指示）

import 'package:flutter/material.dart';
import 'package:tide_lock/data/lock_store.dart';
import 'package:tide_lock/widgets/motion.dart';
import 'package:tide_lock/widgets/tide_logo.dart';

class FirstRun extends StatefulWidget {
  final VoidCallback onDone;
  const FirstRun({super.key, required this.onDone});

  @override
  State<FirstRun> createState() => _FirstRunState();
}

class _FirstRunState extends State<FirstRun> {
  final _pw1 = TextEditingController();
  final _pw2 = TextEditingController();
  final _hint = TextEditingController();
  bool _obscure1 = true, _obscure2 = true;
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _pw1.dispose();
    _pw2.dispose();
    _hint.dispose();
    super.dispose();
  }

  int get _strength {
    final p = _pw1.text;
    if (p.isEmpty) return 0;
    int s = 0;
    if (p.length >= 8) s++;
    if (p.length >= 12) s++;
    if (p.contains(RegExp(r'[A-Z]'))) s++;
    if (p.contains(RegExp(r'[0-9]'))) s++;
    if (p.contains(RegExp(r'[^A-Za-z0-9]'))) s++;
    return s.clamp(0, 5);
  }

  Future<void> _submit() async {
    if (_pw1.text.length < 6) {
      setState(() => _error = '密码至少 6 位');
      return;
    }
    if (_pw1.text != _pw2.text) {
      setState(() => _error = '两次输入的密码不一致');
      return;
    }
    setState(() { _busy = true; _error = null; });
    try {
      await LockStore.initialize(_pw1.text, _hint.text.trim());
    } catch (e) {
      if (!mounted) return;
      setState(() { _busy = false; _error = '初始化失败：$e'; });
      return;
    }
    if (!mounted) return;
    widget.onDone();
  }

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final st = _strength;
    final strengthColor = [
      cs.error, cs.error, cs.tertiary, cs.secondary, cs.primary, cs.primary,
    ][st];
    final strengthLabel = ['', '很弱', '弱', '中', '强', '很强'][st];

    return Scaffold(
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(32),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 480),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  const SizedBox(height: 20),
                  Motion.popIn(
                    child: Container(
                      padding: const EdgeInsets.all(16),
                      decoration: BoxDecoration(
                        color: cs.primaryContainer,
                        borderRadius: BorderRadius.circular(24),
                      ),
                      child: TideLogo(size: 48, color: cs.onPrimaryContainer),
                    ),
                  ),
                  const SizedBox(height: 24),
                  Text('欢迎使用 TideLock',
                      style: Theme.of(context).textTheme.headlineLarge),
                  const SizedBox(height: 12),
                  Text('设置一个主密码，用于加密你的锁定数据库。\n主密码不会被存储，忘记将无法恢复。',
                      style: TextStyle(color: cs.onSurfaceVariant, height: 1.5)),
                  const SizedBox(height: 36),
                  TextField(
                    controller: _pw1,
                    obscureText: _obscure1,
                    onChanged: (_) => setState(() {}),
                    decoration: InputDecoration(
                      labelText: '主密码',
                      prefixIcon: const Icon(Icons.lock_outline),
                      suffixIcon: IconButton(
                        icon: Icon(_obscure1 ? Icons.visibility_outlined : Icons.visibility_off_outlined),
                        onPressed: () => setState(() => _obscure1 = !_obscure1),
                      ),
                    ),
                  ),
                  const SizedBox(height: 8),
                  // 强度条
                  Row(
                    children: [
                      Expanded(
                        child: ClipRRect(
                          borderRadius: BorderRadius.circular(4),
                          child: LinearProgressIndicator(
                            value: st / 5,
                            minHeight: 6,
                            backgroundColor: cs.surfaceContainerHighest,
                            valueColor: AlwaysStoppedAnimation(strengthColor),
                          ),
                        ),
                      ),
                      const SizedBox(width: 12),
                      SizedBox(width: 36, child: Text(strengthLabel, style: TextStyle(fontSize: 12, color: strengthColor))),
                    ],
                  ),
                  const SizedBox(height: 20),
                  TextField(
                    controller: _pw2,
                    obscureText: _obscure2,
                    decoration: InputDecoration(
                      labelText: '确认主密码',
                      prefixIcon: const Icon(Icons.lock_outline),
                      suffixIcon: IconButton(
                        icon: Icon(_obscure2 ? Icons.visibility_outlined : Icons.visibility_off_outlined),
                        onPressed: () => setState(() => _obscure2 = !_obscure2),
                      ),
                      errorText: _error,
                    ),
                  ),
                  const SizedBox(height: 20),
                  TextField(
                    controller: _hint,
                    decoration: const InputDecoration(
                      labelText: '密码提示（可选）',
                      prefixIcon: Icon(Icons.tips_and_updates_outlined),
                    ),
                  ),
                  const SizedBox(height: 36),
                  ElevatedButton(
                    onPressed: _busy ? null : _submit,
                    child: _busy
                        ? const SizedBox(height: 20, width: 20, child: CircularProgressIndicator(strokeWidth: 2))
                        : const Text('开始使用'),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}
