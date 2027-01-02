// PBKDF2 条件分发：native 用 ffi 硬件加速，web 用纯 Dart 兜底。
// 两者输出逐字节一致，不影响数据兼容性。

export 'fast_pbkdf2_native.dart'
    if (dart.library.js) 'fast_pbkdf2_web.dart';
