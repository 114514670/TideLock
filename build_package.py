#!/usr/bin/env python3
# ============================================================
#  最终组装：installer.exe + payload.zip + trailer -> 潮汐应用锁安装程序.exe
#
#  用法（Windows / Linux 均可）：
#    python build_package.py                       # 用 dist/publish6 与 dist/publish10
#    python build_package.py --base-payload old.zip # 复用旧安装包里的 payload，只替换主程序
#    python build_package.py --out "输出文件.exe"
#
#  payload 结构：
#    payload/net6/...    Win7/8/8.1 用（.NET 6 自包含）
#    payload/net10/...   Win10/11 用（.NET 10 自包含）
#    payload/stub_template.exe  看门程序模板
# ============================================================
import os, sys, zipfile, struct, shutil, argparse

ROOT = os.path.dirname(os.path.abspath(__file__))
DIST = os.path.join(ROOT, "dist")
STAGE = os.path.join(DIST, "stage")


def build_from_publish():
    p6 = os.path.join(DIST, "publish6")
    p10 = os.path.join(DIST, "publish10")
    if not os.path.isdir(p6) or not os.path.isdir(p10):
        sys.exit("dist/publish6 或 dist/publish10 不存在：请先 dotnet publish（见 README）")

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

    n6 = copy_all(p6, os.path.join(STAGE, "payload", "net6"))
    n10 = copy_all(p10, os.path.join(STAGE, "payload", "net10"))
    stub = os.path.join(DIST, "stub_template.exe")
    if not os.path.exists(stub):
        sys.exit("缺少 dist/stub_template.exe（先编译看门程序）")
    shutil.copy2(stub, os.path.join(STAGE, "payload", "stub_template.exe"))
    print(f"net6 files: {n6}, net10 files: {n10}")

    zpath = os.path.join(DIST, "payload.zip")
    if os.path.exists(zpath):
        os.remove(zpath)
    with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for base, _, files in os.walk(STAGE):
            for f in files:
                full = os.path.join(base, f)
                arc = os.path.relpath(full, STAGE).replace("\\", "/")
                zf.write(full, arc)
    return zpath


def rebuild_from_base(base_zip):
    """复用旧 payload，只替换主程序 dll 与看门模板（省 150MB 重新发布）"""
    replace = {
        "payload/stub_template.exe": os.path.join(DIST, "stub_template.exe"),
        "payload/net6/TideLock.dll": os.path.join(ROOT, "src", "TideLock.Avalonia", "bin", "Release", "net6.0-windows", "TideLock.dll"),
        "payload/net10/TideLock.dll": os.path.join(ROOT, "src", "TideLock.Avalonia", "bin", "Release", "net10.0-windows", "TideLock.dll"),
        # exe 也替换：应用图标 / 版本资源都在 apphost 里，否则快捷方式还是旧图标
        "payload/net6/TideLock.exe": os.path.join(ROOT, "src", "TideLock.Avalonia", "bin", "Release", "net6.0-windows", "TideLock.exe"),
        "payload/net10/TideLock.exe": os.path.join(ROOT, "src", "TideLock.Avalonia", "bin", "Release", "net10.0-windows", "TideLock.exe"),
    }
    for k, v in replace.items():
        if not os.path.exists(v):
            sys.exit(f"缺少替换文件：{v}")

    out = os.path.join(DIST, "payload.zip")
    if os.path.exists(out):
        os.remove(out)
    with zipfile.ZipFile(base_zip) as zin, \
         zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zout:
        names = set(zin.namelist())
        for name in names:
            data = replace[name] if name in replace else None
            if data:
                with open(data, "rb") as f:
                    zout.writestr(name, f.read())
            else:
                zout.writestr(zin.getinfo(name), zin.read(name))
        for name, path in replace.items():
            if name not in names:
                with open(path, "rb") as f:
                    zout.writestr(name, f.read())
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--base-payload", help="旧安装包里的 payload.zip（复用运行环境）")
    ap.add_argument("--out", default=os.path.join(DIST, "潮汐应用锁安装程序.exe"))
    args = ap.parse_args()

    zpath = rebuild_from_base(args.base_payload) if args.base_payload else build_from_publish()
    zlen = os.path.getsize(zpath)
    print(f"payload.zip: {zlen / 1048576:.1f} MB")

    inst = os.path.join(DIST, "installer.exe")
    if not os.path.exists(inst):
        sys.exit("缺少 dist/installer.exe（先编译原生安装器）")
    if os.path.exists(args.out):
        os.remove(args.out)
    with open(args.out, "wb") as fo:
        with open(inst, "rb") as fi:
            shutil.copyfileobj(fi, fo)
        with open(zpath, "rb") as fi:
            shutil.copyfileobj(fi, fo)
        fo.write(struct.pack("<Q", zlen))
        fo.write(b"TLPK1")
    print(f"FINAL: {args.out} ({os.path.getsize(args.out) / 1048576:.1f} MB)")


if __name__ == "__main__":
    main()
