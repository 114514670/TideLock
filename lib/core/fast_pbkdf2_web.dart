// Web 平台 PBKDF2 兜底：纯 Dart（pointycastle），与 native/OpenSSL 输出逐字节一致。
// Web 无 ffi/硬件加速，600k 轮约 1.8s；可用 Web Worker 后台派生优化（后续）。

import 'dart:typed_data';
import 'package:tide_lock/core/tide_crypto.dart' show pbkdf2Dart;

Uint8List fastPbkdf2(
        Uint8List password, Uint8List salt, int iterations, int length) =>
    pbkdf2Dart(password, salt, iterations, length);

String get pbkdf2Backend => '纯 Dart (Web 兼容模式)';
