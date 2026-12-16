#!/bin/bash
# ============================================================
# 构建原生组件（stub 看门程序 + 安装器）
# 跨平台：路径全部基于脚本所在目录，不依赖任何个人机器的绝对路径。
#
# 依赖 MinGW-w64（x86_64-w64-mingw32-gcc / windres）。
#   - 若已加入 PATH，直接运行即可。
#   - 若知道 MinGW 的 bin 目录，可用 MINGW_BIN 指定：
#       MINGW_BIN=/path/to/mingw/bin ./build_native.sh
#   - 若 MinGW 以 .deb 解包在 MINGW_ROOT（默认 ./tools/mingw-root），
#     脚本会自动解包 tools/mingwdebs/*.deb 并加入 PATH。
# ============================================================
set -e

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SRC="$ROOT/src/TideLock.Native"
DIST="$ROOT/dist"
mkdir -p "$DIST"

# MinGW 定位：优先 PATH 中已有的；否则用 MINGW_BIN 或尝试解包 deb
MINGW_ROOT="${MINGW_ROOT:-$ROOT/tools/mingw-root}"
MINGW_BIN="${MINGW_BIN:-$MINGW_ROOT/bin}"

if ! command -v x86_64-w64-mingw32-gcc >/dev/null 2>&1; then
  if [ ! -x "$MINGW_BIN/x86_64-w64-mingw32-gcc" ] && [ -d "$ROOT/tools/mingwdebs" ]; then
    echo "== 解包 MinGW deb 到 $MINGW_ROOT =="
    mkdir -p "$MINGW_ROOT"
    for d in "$ROOT"/tools/mingwdebs/*.deb; do
      [ -f "$d" ] || continue
      dpkg-deb -x "$d" "$MINGW_ROOT"
    done
  fi
  if [ -d "$MINGW_BIN" ]; then
    export PATH="$MINGW_BIN:$PATH"
    export CPATH="${CPATH:-$MINGW_ROOT/x86_64-w64-mingw32/include}"
    export LIBRARY_PATH="${LIBRARY_PATH:-$MINGW_ROOT/x86_64-w64-mingw32/lib}"
    export LD_LIBRARY_PATH="${LD_LIBRARY_PATH:-$MINGW_ROOT/lib}"
    # Debian 常只有 -posix/-win32 变体，补一个通用名 symlink
    if [ ! -e "$MINGW_BIN/x86_64-w64-mingw32-gcc" ] && [ -e "$MINGW_BIN/x86_64-w64-mingw32-gcc-win32" ]; then
      ln -sf "$MINGW_BIN/x86_64-w64-mingw32-gcc-win32" "$MINGW_BIN/x86_64-w64-mingw32-gcc"
    fi
  fi
fi

if ! command -v x86_64-w64-mingw32-gcc >/dev/null 2>&1; then
  echo "错误：找不到 x86_64-w64-mingw32-gcc。请安装 MinGW-w64 或设置 MINGW_BIN。" >&2
  exit 1
fi

CC=x86_64-w64-mingw32-gcc
WRC=x86_64-w64-mingw32-windres

echo "== stub 看门程序 =="
( cd "$SRC/stub" && \
  "$WRC" stub.rc -O coff -o stub.res.o && \
  "$CC" -municode -mwindows -O2 -s -static -o "$DIST/stub_template.exe" stub.c stub.res.o )
ls -la "$DIST/stub_template.exe"

echo "== installer 安装器 =="
( cd "$SRC/installer" && \
  "$WRC" installer.rc -O coff -o installer.res.o && \
  "$CC" -municode -mwindows -O2 -static -o "$DIST/installer.exe" \
     installer.c miniz.c miniz_tinfl.c miniz_tdef.c miniz_zip.c installer.res.o \
     -lgdi32 -luser32 -lshell32 -lole32 -luuid -ladvapi32 -lmsimg32 )
ls -la "$DIST/installer.exe"
echo "== native done =="
