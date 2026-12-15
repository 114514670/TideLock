# -*- coding: utf-8 -*-
"""生成 TideLock 扁平图标（纯色，无渐变）。
设计：MD3 主色圆角方形底座 + 扁平白色锁 + 锁身三道潮汐波纹。
用法：python tools/make_icon.py
"""
import math
import os
from PIL import Image, ImageDraw

S = 1024
PRIMARY = (103, 80, 164, 255)   # MD3 #6750A4
WHITE = (255, 255, 255, 255)

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_ICO = os.path.join(ROOT, "src", "TideLock.Avalonia", "icon.ico")
OUT_PNG = os.path.join(ROOT, "src", "TideLock.Avalonia", "brand.png")
ICO_COPIES = [
    os.path.join(ROOT, "src", "TideLock.Native", "installer", "icon.ico"),
    os.path.join(ROOT, "src", "TideLock.Native", "res", "icon.ico"),
    os.path.join(ROOT, "src", "TideLock.Native", "stub", "icon.ico"),
]


def draw_master():
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    # 底座：扁平圆角方形（圆角比例与卡片图标统一）
    d.rounded_rectangle([0, 0, S - 1, S - 1], radius=280, fill=PRIMARY)

    cx, cy = 512, 360
    R, W = 157, 76            # 锁梁中心线半径 / 描边宽度
    body_top, legs_bottom = 470, 500

    def shackle(r):
        pts = [(cx - r, legs_bottom), (cx - r, cy)]
        for i in range(65):
            a = math.pi - math.pi * i / 64
            pts.append((cx + r * math.cos(a), cy - r * math.sin(a)))
        pts.append((cx + r, legs_bottom))
        return pts

    # 锁梁：两段竖直短边 + 上方半圆（不再是纯半圆）
    d.polygon(shackle(R + W / 2), fill=WHITE)
    d.polygon(shackle(R - W / 2), fill=PRIMARY)

    # 锁身
    d.rounded_rectangle([296, body_top, 728, 840], radius=100, fill=WHITE)

    # 一道潮汐波纹（锁身内的负空间）
    def wave(y0, amp, width=30):
        pts = []
        for i in range(0, 121):
            x = 392 + i * (240 / 120)
            y = y0 + amp * math.sin(2 * math.pi * i / 120)
            pts.append((x, y))
        d.line(pts, fill=PRIMARY, width=width, joint="curve")
        r = width / 2
        for (x, y) in (pts[0], pts[-1]):
            d.ellipse([x - r, y - r, x + r, y + r], fill=PRIMARY)

    wave(650, 26)
    return img


def main():
    master = draw_master()
    master.resize((512, 512), Image.LANCZOS).save(OUT_PNG, format="PNG")
    sizes = [(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)]
    master.save(OUT_ICO, format="ICO", sizes=sizes)
    for p in ICO_COPIES:
        os.makedirs(os.path.dirname(p), exist_ok=True)
        master.save(p, format="ICO", sizes=sizes)
    print("icon written:", OUT_ICO)
    print("brand written:", OUT_PNG)


if __name__ == "__main__":
    main()
