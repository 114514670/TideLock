// TideLock 加密栈 Dart 移植：PBKDF2 + HMAC-SHA256 子密钥 + AES-256-GCM + 完整封印
// 依赖 pointycastle（纯 Dart）。目标：与 C# 源码字节级一致。

import 'dart:convert';
import 'dart:typed_data';
import 'package:pointycastle/export.dart';
import 'tide_core.dart' show drift, undrift;

class TideKeys {
  final Uint8List aes1, aes2, drift1, drift2;
  TideKeys(this.aes1, this.aes2, this.drift1, this.drift2);
}

Uint8List _u8(List<int> b) => Uint8List.fromList(b);

/// PBKDF2-HMAC-SHA256（pointycastle 纯 Dart，作为兼容兜底）
/// 生产环境应通过 subKeys 的 pbkdf2Fn 注入 fastPbkdf2 以启用硬件加速。
Uint8List pbkdf2Dart(Uint8List password, Uint8List salt, int iterations, int length) {
  final pw = Uint8List.fromList(password);
  final mac = HMac(SHA256Digest(), 64)..init(KeyParameter(pw));
  final deriver = PBKDF2KeyDerivator(mac)
    ..init(Pbkdf2Parameters(Uint8List.fromList(salt), iterations, length));
  return Uint8List.fromList(deriver.process(pw));
}

Uint8List hmacSha256(Uint8List key, List<int> data) {
  // 关键：传入 key/data 的副本。pointycastle 的 HMac/PBKDF2 内部会持有
  // 数组引用并改写 buffer，共享同一实例会导致后续调用结果被污染（Drift2 出错的根因）。
  final mac = HMac(SHA256Digest(), 64)
    ..init(KeyParameter(Uint8List.fromList(key)));
  return mac.process(Uint8List.fromList(data));
}

const int pbkdf2Rounds = 600000;
final Uint8List siteSalt = ascii.encode('CYH-SITE-TIDE3-SALT!');

/// 派生子密钥组（与 C# SubKeys 一致）
/// pbkdf2Fn 可注入高性能实现（如 fastPbkdf2）；默认用纯 Dart 兜底。
TideKeys subKeys(String password, Uint8List salt,
    {Uint8List Function(Uint8List, Uint8List, int, int)? pbkdf2Fn}) {
  final derive = pbkdf2Fn ?? pbkdf2Dart;
  final master = derive(_u8(utf8.encode(password)), salt, pbkdf2Rounds, 32);
  Uint8List sub(String tag) =>
      hmacSha256(master, utf8.encode('TIDE3/$tag'));
  return TideKeys(
    sub('AES-GATE-1'),
    sub('AES-GATE-2'),
    sub('TIDE-DRIFT-1'),
    sub('TIDE-DRIFT-2'),
  );
}

/// AES-256-GCM 加密，输出 ciphertext||tag（与 WebCrypto/C# 布局一致）
Uint8List aesGcmEncrypt(
    Uint8List key, Uint8List iv, Uint8List plaintext, Uint8List aad) {
  final cipher = GCMBlockCipher(AESEngine())
    ..init(true, AEADParameters(KeyParameter(key), 128, iv, aad));
  return cipher.process(plaintext); // ct||tag
}

Uint8List aesGcmDecrypt(
    Uint8List key, Uint8List iv, Uint8List ctAndTag, Uint8List aad) {
  final cipher = GCMBlockCipher(AESEngine())
    ..init(false, AEADParameters(KeyParameter(key), 128, iv, aad));
  return cipher.process(ctAndTag);
}

/// 完整 TIDE3 封印（与 C# SealBytes 一致）
/// 布局: TIDE3 | salt16 | iv1(12) | iv2(12) | c2 = AES2(iv2, Drift(AES1(iv1, Drift(plain))))
Uint8List sealBytesWith(TideKeys k, Uint8List plain, Uint8List iv1,
    Uint8List iv2, Uint8List salt16) {
  final header = Uint8List(45);
  header.setRange(0, 5, ascii.encode('TIDE3'));
  header.setRange(5, 21, salt16);
  header.setRange(21, 33, iv1);
  header.setRange(33, 45, iv2);
  final d = Uint8List.fromList(drift(plain, k.drift1));
  final c1 = aesGcmEncrypt(k.aes1, iv1, d, header); // ct||tag
  final c1d = Uint8List.fromList(drift(c1, k.drift2));
  final c2 = aesGcmEncrypt(k.aes2, iv2, c1d, header);
  final out = Uint8List(45 + c2.length);
  out.setRange(0, 45, header);
  out.setRange(45, out.length, c2);
  return out;
}

/// 完整 TIDE3 解封（与 C# UnsealBytes 一致）
Uint8List unsealBytesImpl(TideKeys k, Uint8List data) {
  if (data.length < 77) throw const FormatException('封印过短');
  final iv1 = Uint8List.fromList(data.sublist(21, 33));
  final iv2 = Uint8List.fromList(data.sublist(33, 45));
  final header = Uint8List.fromList(data.sublist(0, 45));
  if (ascii.decode(data.sublist(0, 5)) != 'TIDE3') {
    throw const FormatException('封印魔数错误');
  }
  final c2 = Uint8List.fromList(data.sublist(45));
  final c1d = aesGcmDecrypt(k.aes2, iv2, c2, header);
  final c1 = Uint8List.fromList(undrift(c1d, k.drift2));
  final d = aesGcmDecrypt(k.aes1, iv1, c1, header);
  return Uint8List.fromList(undrift(d, k.drift1));
}
