// TideService —— 加密服务门面
// 统一注入高性能 PBKDF2（硬件加速）+ 进程内密钥缓存 + 后台 isolate 派生。

import 'dart:convert';
import 'dart:typed_data';
import 'package:crypto/crypto.dart';
import 'package:flutter/foundation.dart' show compute;
import 'tide_crypto.dart';
import 'fast_pbkdf2.dart';

/// 在独立 isolate 中派生子密钥（顶层函数，compute 可跨 isolate 发送）
/// 这样 600k 轮 PBKDF2 即使耗时较长也不会阻塞 UI 线程。
TideKeys _deriveKeysInIsolate(String password) =>
    subKeys(password, siteSalt, pbkdf2Fn: fastPbkdf2);

class TideService {
  TideService._();

  /// 密钥缓存：key = 密码的 SHA-256 摘要（绝不把明文密码当 key 常驻）
  static final Map<String, TideKeys> _cache = {};
  static const int _maxCache = 64;

  static String _cacheKey(String password) =>
      sha256.convert(utf8.encode(password)).toString();

  /// 同步派生/获取密钥组（缓存命中 0ms；未命中会短暂阻塞当前线程 ~120ms）
  static TideKeys keys(String password) {
    final ck = _cacheKey(password);
    final hit = _cache[ck];
    if (hit != null) return hit;
    final k = _deriveKeysInIsolate(password);
    _put(ck, k);
    return k;
  }

  /// 异步派生/获取密钥组：缓存命中立即返回，未命中放到后台 isolate。
  /// UI 线程零阻塞，是解决解锁/初始化卡顿的核心。
  static Future<TideKeys> keysAsync(String password) async {
    final ck = _cacheKey(password);
    final hit = _cache[ck];
    if (hit != null) return hit;
    final k = await compute(_deriveKeysInIsolate, password);
    _put(ck, k);
    return k;
  }

  static void _put(String ck, TideKeys k) {
    if (_cache.length >= _maxCache) _cache.clear();
    _cache[ck] = k;
  }

  /// 清缓存（改主密码后调用）
  static void clearCache() => _cache.clear();

  static int get cachedCount => _cache.length;
  static String get backend => pbkdf2Backend;

  // ---- 封印/解封（复用 tide_crypto）----
  static Uint8List sealBytes(TideKeys keys, Uint8List plain,
          Uint8List iv1, Uint8List iv2) =>
      sealBytesWith(keys, plain, iv1, iv2, siteSalt.sublist(0, 16));

  static Uint8List unsealBytes(TideKeys keys, Uint8List data) =>
      unsealBytesImpl(keys, data);
}
