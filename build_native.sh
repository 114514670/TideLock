#!/bin/bash
# 构建原生组件（stub 看门程序 + 安装器）
set -e
ROOT=/home/z/my-project/applock
SRC=$ROOT/src/TideLock.Native
MINGW=/home/z/tools/mingw-root/usr

# 解包 deb 到 mingw-root
if [ ! -f "$MINGW/bin/x86_64-w64-mingw32-gcc" ]; then
  mkdir -p /home/z/tools/mingw-root
  for d in /home/z/tools/mingwdebs/*.deb; do
    dpkg-deb -x "$d" /home/z/tools/mingw-root
  done
fi

export PATH="$MINGW/bin:$PATH"
export CPATH="$MINGW/x86_64-w64-mingw32/include"
export LIBRARY_PATH="$MINGW/x86_64-w64-mingw32/lib"
export LD_LIBRARY_PATH="$MINGW/lib"

# gcc 通用名 symlink（Debian 只提供 -posix/-win32 变体）
if [ ! -e "$MINGW/bin/x86_64-w64-mingw32-gcc" ]; then
  ln -sf "$MINGW/bin/x86_64-w64-mingw32-gcc-win32" "$MINGW/bin/x86_64-w64-mingw32-gcc"
fi

CC=x86_64-w64-mingw32-gcc
WRC=x86_64-w64-mingw32-windres
AR=x86_64-w64-mingw32-ar

echo "== stub =="
cd $SRC/stub
$WRC stub.rc -O coff -o stub.res.o
$CC -municode -mwindows -O2 -s -static -o $ROOT/dist/stub_template.exe stub.c stub.res.o
ls -la $ROOT/dist/stub_template.exe

echo "== installer =="
cd $SRC/installer
$WRC installer.rc -O coff -o installer.res.o
$CC -municode -mwindows -O2 -static -o $ROOT/dist/installer.exe \
   installer.c miniz.c miniz_tinfl.c miniz_tdef.c miniz_zip.c installer.res.o \
   -lgdi32 -luser32 -lshell32 -lole32 -luuid -ladvapi32 -lmsimg32
ls -la $ROOT/dist/installer.exe
echo "== native done =="
