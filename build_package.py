#!/usr/bin/env python3
"""最终组装：installer.exe + payload.zip + trailer → 潮汐应用锁安装程序.exe"""
import os, sys, zipfile, struct, shutil

ROOT = "/home/z/my-project/applock"
DIST = os.path.join(ROOT, "dist")
P6 = os.path.join(DIST, "publish6")
P10 = os.path.join(DIST, "publish10")
STAGE = os.path.join(DIST, "stage")

def main():
    # 1. 组装 payload 目录
    if os.path.exists(STAGE):
        shutil.rmtree(STAGE)
    os.makedirs(os.path.join(STAGE, "payload", "net6"))
    os.makedirs(os.path.join(STAGE, "payload", "net10"))

    def copy_all(src, dst):
        n = 0
        for f in os.listdir(src):
            s = os.path.join(src, f)
            if os.path.isfile(s):
                shutil.copy2(s, os.path.join(dst, f))
                n += 1
        return n

    n6 = copy_all(P6, os.path.join(STAGE, "payload", "net6"))
    n10 = copy_all(P10, os.path.join(STAGE, "payload", "net10"))
    shutil.copy2(os.path.join(DIST, "stub_template.exe"),
                 os.path.join(STAGE, "payload", "stub_template.exe"))
    print(f"net6 files: {n6}, net10 files: {n10}")

    # 2. zip（deflate 9）
    zpath = os.path.join(DIST, "payload.zip")
    if os.path.exists(zpath): os.remove(zpath)
    with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for base, _, files in os.walk(STAGE):
            for f in files:
                full = os.path.join(base, f)
                arc = os.path.relpath(full, STAGE).replace("\\", "/")
                zf.write(full, arc)
    zlen = os.path.getsize(zpath)
    print(f"payload.zip: {zlen/1048576:.1f} MB")

    # 3. 组装单 EXE
    inst = os.path.join(DIST, "installer.exe")
    out = os.path.join(DIST, "潮汐应用锁安装程序.exe")
    with open(out, "wb") as fo:
        with open(inst, "rb") as fi:
            fo.write(fi.read())
        with open(zpath, "rb") as fi:
            fo.write(fi.read())
        fo.write(struct.pack("<Q", zlen))
        fo.write(b"TLPK1")
    print(f"FINAL: {out} ({os.path.getsize(out)/1048576:.1f} MB)")

if __name__ == "__main__":
    main()
