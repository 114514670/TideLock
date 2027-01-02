// LockStore —— 加密的锁定数据库（与 C# 版格式兼容）
// 内容: JSON { hint, apps:[{exePath,name,hint,lockedAt,...}] } 经 TIDE3 封印
// 不存任何密码/哈希 —— 主密码正确性 = 解密成功。

import 'dart:convert';
import 'dart:math';
import 'dart:typed_data';
import 'package:shared_preferences/shared_preferences.dart';
import '../core/tide_service.dart';

/// 打开数据库的结果（区分密码错误与文件损坏）
enum StoreOpenResult { ok, wrongPassword, corrupted, missing }

class LockEntry {
  String exePath;
  String name;
  String? hint;
  int lockedAt;
  int vaultSize;
  int vaultStamp;
  String? vaultQuick;
  String? stubHash;

  LockEntry({
    required this.exePath,
    required this.name,
    this.hint,
    int? lockedAt,
    this.vaultSize = 0,
    this.vaultStamp = 0,
    this.vaultQuick,
    this.stubHash,
  }) : lockedAt = lockedAt ?? DateTime.now().millisecondsSinceEpoch;

  Map<String, dynamic> toJson() => {
        'exePath': exePath,
        'name': name,
        'hint': hint,
        'lockedAt': lockedAt,
        'vaultSize': vaultSize,
        'vaultStamp': vaultStamp,
        'vaultQuick': vaultQuick,
        'stubHash': stubHash,
      };

  factory LockEntry.fromJson(Map<String, dynamic> j) => LockEntry(
        exePath: (j['exePath'] as String?) ?? '',
        name: (j['name'] as String?) ?? '',
        hint: j['hint'] as String?,
        lockedAt: (j['lockedAt'] as num?)?.toInt(),
        vaultSize: (j['vaultSize'] as num?)?.toInt() ?? 0,
        vaultStamp: (j['vaultStamp'] as num?)?.toInt() ?? 0,
        vaultQuick: j['vaultQuick'] as String?,
        stubHash: j['stubHash'] as String?,
      );
}

class LockDb {
  String? hint;
  List<LockEntry> apps;

  LockDb({this.hint, List<LockEntry>? apps}) : apps = apps ?? [];

  Map<String, dynamic> toJson() => {
        'hint': hint,
        'apps': apps.map((e) => e.toJson()).toList(),
      };

  factory LockDb.fromJson(Map<String, dynamic> j) {
    final raw = j['apps'];
    final list = raw is List
        ? raw.whereType<Map<String, dynamic>>()
            .map(LockEntry.fromJson)
            .toList()
        : <LockEntry>[];
    return LockDb(hint: j['hint'] as String?, apps: list);
  }
}

class LockStore {
  static const _key = 'tidelock.store';
  static const _checkKey = 'tidelock.check';
  static const _checkMagic = 'TIDELOCK-CHECK';
  static final Random _rng = Random.secure();

  static SharedPreferences? _prefs;
  /// 缓存初始化 Future，避免并发调用重复创建实例（竞态修复）
  static Future<SharedPreferences>? _initFuture;

  static Future<SharedPreferences> init() =>
      _initFuture ??= SharedPreferences.getInstance().then((p) {
        _prefs = p;
        return p;
      });

  static SharedPreferences? get prefsOrNull => _prefs;
  static bool get exists => _prefs?.containsKey(_key) ?? false;

  /// 生成 12 字节随机 IV（比 List.generate 更高效）
  static Uint8List _randomIv() {
    final iv = Uint8List(12);
    for (int i = 0; i < 12; i++) { iv[i] = _rng.nextInt(256); }
    return iv;
  }

  /// 初始化/重置主密码（后台派生，UI 不卡）
  static Future<void> initialize(String masterPassword, String hint) async {
    final k = await TideService.keysAsync(masterPassword);
    final p = await init();
    final sealCheck = TideService.sealBytes(
        k, Uint8List.fromList(utf8.encode(_checkMagic)), _randomIv(), _randomIv());
    final db = LockDb(hint: hint.trim().isEmpty ? null : hint.trim());
    final sealDb = TideService.sealBytes(
        k, Uint8List.fromList(utf8.encode(jsonEncode(db.toJson()))),
        _randomIv(), _randomIv());
    // 一次性写入两次，减少异步往返
    await p.setString(_checkKey, base64.encode(sealCheck));
    await p.setString(_key, base64.encode(sealDb));
    // 保留刚派生的密钥缓存，避免首屏再算一次 600k PBKDF2
  }

  /// 保存（重新封印整个库，后台密钥派生）
  static Future<void> save(String masterPassword, LockDb db) async {
    final p = await init();
    final k = await TideService.keysAsync(masterPassword);
    final json = jsonEncode(db.toJson());
    final seal = TideService.sealBytes(
        k, Uint8List.fromList(utf8.encode(json)), _randomIv(), _randomIv());
    await p.setString(_key, base64.encode(seal));
  }

  /// 读取并验证主密码；返回值精确区分密码错误/损坏
  static Future<StoreOpenResult> openWithResult(
      String masterPassword, void Function(LockDb db) onSuccess) async {
    final p = await init();
    final s = p.getString(_key);
    if (s == null) return StoreOpenResult.missing;
    Uint8List seal;
    try {
      seal = base64.decode(s);
    } catch (_) {
      return StoreOpenResult.corrupted;
    }
    // GCM tag 错误 = 密码错误；其它解析错误 = 文件损坏
    late Uint8List plain;
    try {
      final k = await TideService.keysAsync(masterPassword);
      plain = TideService.unsealBytes(k, seal);
    } on FormatException catch (_) {
      return StoreOpenResult.corrupted;
    } catch (_) {
      // GCM tag 校验失败 → 密码错误
      return StoreOpenResult.wrongPassword;
    }
    try {
      final decoded = jsonDecode(utf8.decode(plain));
      if (decoded is! Map<String, dynamic>) return StoreOpenResult.corrupted;
      onSuccess(LockDb.fromJson(decoded));
      return StoreOpenResult.ok;
    } catch (_) {
      return StoreOpenResult.corrupted;
    }
  }

  /// 兼容旧接口：密码错或损坏均返回 null
  static Future<LockDb?> open(String masterPassword) async {
    LockDb? result;
    final r = await openWithResult(masterPassword, (db) => result = db);
    return r == StoreOpenResult.ok ? result : null;
  }

  /// 校验主密码是否正确（不打开库）
  static Future<bool> verifyCheck(String masterPassword) async {
    final p = await init();
    final s = p.getString(_checkKey);
    if (s == null) return false;
    try {
      final k = await TideService.keysAsync(masterPassword);
      final plain = TideService.unsealBytes(k, base64.decode(s));
      return utf8.decode(plain) == _checkMagic;
    } catch (_) {
      return false;
    }
  }

  static Future<void> clearAll() async {
    final p = await init();
    await p.remove(_key);
    await p.remove(_checkKey);
    TideService.clearCache();
  }
}
