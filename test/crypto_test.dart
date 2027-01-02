import 'dart:convert';
import 'dart:typed_data';
import 'package:flutter_test/flutter_test.dart';
import 'package:tide_lock/core/tide_service.dart';
import 'package:tide_lock/core/tide_crypto.dart';
import 'package:tide_lock/core/fast_pbkdf2.dart';

List<int> uh(String s) {
  final r = <int>[];
  for (int i = 0; i < s.length; i += 2) {
    r.add(int.parse(s.substring(i, i + 2), radix: 16));
  }
  return r;
}
String hx(List<int> b) =>
    b.map((x) => (x & 0xFF).toRadixString(16).padLeft(2, '0')).join();

void main() {
  test('C# 黄金向量：子密钥与完整封印逐字节一致', () {
    final k = TideService.keys('1234');
    expect(hx(k.aes1),
        '17c1219d40fb7aa0b9e15a6aabfb649161ebbd2679fbe1ed545e1c9cbc4fe890');
    expect(hx(k.aes2),
        '19a5403ec16e3242cd2a81df6fbeb1a32a6262e1a60422df8bfd998d67d07381');
    expect(hx(k.drift1),
        'd332bf4be40f2127b135708a12fd4059b366abb8fdf9043d6453de8db35275b2');
    expect(hx(k.drift2),
        'f9379e528284a479b3027c8a6485c01db865fbcd1cc7682ac2fd7cba31d17c2e');

    final pt = Uint8List.fromList(uh(
        '000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f'));
    final iv1 = Uint8List.fromList(List.generate(12, (i) => 0x10 + i));
    final iv2 = Uint8List.fromList(List.generate(12, (i) => 0x20 + i));
    final seal = TideService.sealBytes(k, pt, iv1, iv2);
    expect(hx(seal),
        '54494445334359482d534954452d54494445332d53101112131415161718191a1b202122232425262728292a2b3cfc85b712f94925dc3dc98f42b6ba8b0749da40dbf257ca2e444527e7fc8a649100242093c0ecadab42309511959acbbcd38e07f7d4d47b8c13b32e4bfa21f3');
    expect(hx(TideService.unsealBytes(k, seal)), hx(pt));
  });

  test('fastPbkdf2 与纯 Dart 输出一致', () {
    final pw = Uint8List.fromList(utf8.encode('Test1234'));
    final salt = siteSalt;
    final fast = fastPbkdf2(pw, salt, 600000, 32);
    final pure = pbkdf2Dart(pw, salt, 600000, 32);
    expect(hx(fast), hx(pure));
  });

  test('错误密码解封抛异常', () {
    final k1 = TideService.keys('1234');
    final k2 = TideService.keys('wrong');
    final seal = TideService.sealBytes(
        k1, Uint8List.fromList(utf8.encode('secret')),
        Uint8List(12), Uint8List.fromList(List.filled(12, 1)));
    expect(() => TideService.unsealBytes(k2, seal), throwsA(isA<Exception>()));
  });
}
