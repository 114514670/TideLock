#!/usr/bin/env python3
"""生成 TideLock 图标：紫蓝渐变圆角底 + 白色锁形（潮汐应用锁）"""
import struct, math, zlib

S = 256
BG1 = (0x7C, 0x6C, 0xF0)   # 紫蓝 (左上)
BG2 = (0x5A, 0x8A, 0xF0)   # 蓝   (右下)
WHITE = (255, 255, 255)
INK = (0x5A, 0x62, 0xC8)   # 锁孔颜色（深紫蓝）

def px(x, y, c, a=255):
    if 0 <= x < S and 0 <= y < S:
        buf[y*S + x] = (c[2], c[1], c[0], a)   # BGRA

buf = [None] * (S*S)

# 圆角矩形渐变底
R = 56
for y in range(S):
    for x in range(S):
        # 圆角判断
        cx = min(max(x, R), S-1-R); cy = min(max(y, R), S-1-R)
        if math.hypot(x-cx, y-cy) > R:
            continue
        t = (x + y) / (2*S)
        r = int(BG1[0] + (BG2[0]-BG1[0])*t)
        g = int(BG1[1] + (BG2[1]-BG1[1])*t)
        b = int(BG1[2] + (BG2[2]-BG1[2])*t)
        px(x, y, (r, g, b))

# 锁体（白色圆角矩形）
def rrect(x0, y0, x1, y1, r, c):
    for y in range(y0, y1):
        for x in range(x0, x1):
            dx = 0
            if x < x0 + r and y < y0 + r:
                if math.hypot(x-(x0+r), y-(y0+r)) > r: continue
            if x > x1-1-r and y < y0 + r:
                if math.hypot(x-(x1-1-r), y-(y0+r)) > r: continue
            if x < x0 + r and y > y1-1-r:
                if math.hypot(x-(x0+r), y-(y1-1-r)) > r: continue
            if x > x1-1-r and y > y1-1-r:
                if math.hypot(x-(x1-1-r), y-(y1-1-r)) > r: continue
            px(x, y, c)

rrect(72, 108, 184, 196, 18, WHITE)

# 锁梁（上半圆弧环）
shackle_r_out, shackle_r_in = 40, 20
cx, cy = 128, 112
for y in range(cy - shackle_r_out - 4, cy + 6):
    for x in range(cx - shackle_r_out - 4, cx + shackle_r_out + 4):
        d = math.hypot(x-cx, y-cy)
        if y <= cy and shackle_r_in <= d <= shackle_r_out:
            px(x, y, WHITE)

# 锁孔（深色圆 + 短条）
for y in range(140, 164):
    for x in range(116, 140):
        if math.hypot(x-128, y-152) <= 11:
            px(x, y, INK)
for y in range(152, 178):
    for x in range(124, 132):
        px(x, y, INK)

# ---- ICO 封装（BGRA DIB + AND mask）----
def make_ico(size):
    w = h = size
    # 重采样（box 采样）
    small = []
    scale = S / size
    for y in range(size):
        row = []
        for x in range(size):
            sx0 = int(x*scale); sy0 = int(y*scale)
            sx1 = max(int((x+1)*scale), sx0+1); sy1 = max(int((y+1)*scale), sy0+1)
            rs = gs = bs = as_ = cnt = 0
            for sy in range(sy0, min(sy1, S)):
                for sx in range(sx0, min(sx1, S)):
                    p = buf[sy*S + sx]
                    if p is not None:
                        rs += p[0]; gs += p[1]; bs += p[2]; as_ += p[3]; cnt += 1
            if cnt:
                row.append((rs//cnt & 0xFF, gs//cnt & 0xFF, bs//cnt & 0xFF, as_//cnt))
            else:
                row.append((0, 0, 0, 0))
        small.append(row)

    # BITMAPINFOHEADER (xors+and → 高度×2)
    hdr = struct.pack('<IiiHHIIiiII', 40, w, h*2, 1, 32, 0, w*h*4 + ((h * ((w+31)//32*4))), 0, 0, 0, 0)
    # XOR BGRA（DIB 是自底向上）
    xor = b''.join(b''.join(struct.pack('<BBBB', *px) for px in row) for row in reversed(small))
    # AND mask：每行 (w+31)//32*4 字节，全 0
    andmask = b'\x00' * (((w + 31) // 32) * 4 * h)
    return hdr + xor + andmask

sizes = [256, 64, 48, 32, 16]
images = [make_ico(s) for s in sizes]

count = len(sizes)
entries = b''
offset = 6 + 16 * count
data = b''
for s, img in zip(sizes, images):
    wbyte = 0 if s >= 256 else s
    entries += struct.pack('<BBBBHHII', wbyte, wbyte, 0, 0, 1, 32, len(img), offset)
    data += img
    offset += len(img)

ico = struct.pack('<HHH', 0, 1, count) + entries + data
out = __file__.replace('gen_icon.py', 'icon.ico')
open(out, 'wb').write(ico)
print(f"icon.ico written: {len(ico)} bytes ({sizes})")
