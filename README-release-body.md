# TideLock 6.1.0（Flutter 标准安装包版）

基于 **Flutter 3.22.3 / Material You**，打包为 **Inno Setup 6 标准 Windows 安装程序**，通过 GitHub Actions `windows-2022` 原生 MSVC 构建 + 真机窗口像素冒烟测试。

## 下载
- **TideLock-6.1.0-Setup.exe** — 标准安装程序（简体中文+英文、可选桌面图标、装完可直接启动、普通用户无需管理员权限即可安装）
- **TideLock-6.1.0-win64-portable.zip** — 免安装绿色版
- **SHA256SUMS.txt** — 文件校验清单
- **windows-native-smoke-6.1.0.png** — 真 Windows 运行冒烟截图

## 系统支持
- Windows 7 SP1 / 8 / 8.1 / 10 / 11（x64），Flutter 固定 **3.22.3**（最后一个官方支持 Win7 的稳定版），内置 Win7 PathCch 兼容 DLL。
- 若 Win7 双击异常，请确认系统已安装 Visual C++ 2015-2019 可再发行组件。

## 与桌面版的关系
- 加密核心与 C# 桌面版封印格式字节级兼容（双向互通）。
- Windows 原生看门程序、托盘等系统级能力仍在接入中，详见 README。

## 校验
下载后可执行 `certutil -hashfile TideLock-6.1.0-Setup.exe SHA256` 对照 SHA256SUMS.txt。

CYH与Hy4.1Flash制作
