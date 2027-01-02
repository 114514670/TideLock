// TideLock 潮汐算法 V4 —— Dart 移植（用于验证与 C# 字节级一致）
// 关键：Dart int 为 64 位有符号，必须用 mask32 模拟 C# uint 的 unchecked 32 位溢出语义。

const int _m = 0xFFFFFFFF;

int _mask(int x) => x & _m;

/// 32 位无符号乘法（模拟 C# unchecked(a*b)）
int _imul(int a, int b) => _mask(_mask(a) * _mask(b));

/// 32 位循环左移
int _rol(int x, int n) {
  x = _mask(x);
  return _mask((x << n) | (x >> (32 - n)));
}

/// 潮汐流 RNG —— 与 C# TideRng 位级一致
class TideRng {
  final List<int> _s = [0x243F6A88, 0x85A308D3, 0x13198A2E, 0x03707344];

  TideRng(List<int> keyBytes, int domain) {
    int acc = _imul(_mask(domain), 0x9E3779B9);
    for (int i = 0; i < keyBytes.length; i++) {
      acc = _mask(acc + _mask(keyBytes[i]) + 0x5A5A);
      final j = i & 3;
      _s[j] = _imul(_mask(_s[j] ^ acc), 0x85EBCA6B) ^ (_mask(_s[j]) >> 13);
      _s[j] = _mask(_s[j]);
      if ((i & 7) == 7) {
        final jn = (i + 1) & 3;
        _s[jn] = _mask(_s[jn] + _s[j]);
      }
    }
    for (int i = 0; i < 16; i++) { next(); }
  }

  int next() {
    final r = _imul(_rol(_imul(_mask(_s[1]), 5), 7), 9);
    final t = _mask(_mask(_s[1]) << 9);
    _s[2] = _mask(_s[2] ^ _s[0]);
    _s[3] = _mask(_s[3] ^ _s[1]);
    _s[1] = _mask(_s[1] ^ _s[2]);
    _s[0] = _mask(_s[0] ^ _s[3]);
    _s[2] = _mask(_s[2] ^ t);
    _s[3] = _rol(_s[3], 11);
    return _mask(r);
  }
}

/// 潮汐链 —— 与 C# TideChainCipher.Run 位级一致
List<int> tideChain(List<int> bytes, List<int> key, int domain,
    {required bool forward, required bool inverse}) {
  final n = bytes.length;
  final o = List<int>.from(bytes);
  if (n == 0) return o;
  final rng = TideRng(key, domain);
  int tide = rng.next(), flow = rng.next();
  for (int k = 0; k < n; k++) {
    if (k > 0 && (k & 3) == 0) flow = rng.next();
    final idx = forward ? k : (n - 1 - k);
    var x = _mask(tide ^ _imul(_mask(idx + 0x1F), 0x9E3779B1) ^ 0x632BE59B);
    x = _imul(_mask(x ^ (x >> 15)), 0x2C1B3C6D);
    x = _imul(_mask(x ^ (x >> 12)), 0x297A2D39);
    x = _mask(x ^ (x >> 15));
    final cur = o[idx];
    final nxt = _mask(cur ^ (x & 0xFF) ^ (flow & 0xFF) ^ (tide & 0xFF)) & 0xFF;
    o[idx] = nxt;
    final feed = inverse ? cur : nxt;
    tide = _rol(_mask(tide + _imul(_mask(feed), 31) + _mask(idx)), 7);
  }
  return o;
}

/// 潮汐置换 —— 与 C# TidePermuteCipher.Run 位级一致
List<int> tidePermute(List<int> bytes, List<int> key, int domain,
    {required bool inverse}) {
  final n = bytes.length;
  final o = List<int>.from(bytes);
  if (n < 2) return o;
  final rng = TideRng(key, domain);
  final swaps = List<int>.filled(n - 1, 0);
  for (int i = n - 1, si = 0; i > 0; i--, si++) {
    swaps[si] = _mask(rng.next() % (i + 1));
  }
  if (!inverse) {
    int si = 0;
    for (int i = n - 1; i > 0; i--) {
      final j = swaps[si++];
      final tmp = o[i]; o[i] = o[j]; o[j] = tmp;
    }
  } else {
    for (int i = 1; i < n; i++) {
      final j = swaps[n - 1 - i];
      final tmp = o[i]; o[i] = o[j]; o[j] = tmp;
    }
  }
  return o;
}

/// 潮汐扩散漂移
List<int> drift(List<int> b, List<int> key) {
  b = tideChain(b, key, 0x51, forward: true, inverse: false);
  b = tidePermute(b, key, 0x51, inverse: false);
  b = tideChain(b, key, 0xA7, forward: false, inverse: false);
  return b;
}

List<int> undrift(List<int> b, List<int> key) {
  b = tideChain(b, key, 0xA7, forward: false, inverse: true);
  b = tidePermute(b, key, 0x51, inverse: true);
  b = tideChain(b, key, 0x51, forward: true, inverse: true);
  return b;
}
