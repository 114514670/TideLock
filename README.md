# TideLock Flutter 版（v6.1.0）

基于 **Flutter 3.22.3 / Dart 3.4.4** 的原汁原味 **Material You (Material 3)** 潮汐应用锁重构版。加密核心已通过 PoC 与 C# 桌面版**双向字节级互通验证**，老用户封印数据零风险。

## 已实现

### 原汁原味 Material You（v2 视觉与动效升级）
- **底部悬浮胶囊导航栏**（`FloatingNavBar`）：底部居中药丸、双层柔和阴影、弹性滑动指示胶囊、图标缩放与切换动画
- **底部向上渐变 scrim**：从内容自然过渡到带品牌色调的底部，胶囊悬浮层次感明显
- **高空间利用率**：紧凑标题栏、保护状态渐变横幅（数字滚动动画）、紧凑列表项（图标/路径/已锁徽标）、去掉大块空白与通栏 AppBar
- **统一动效库**（`widgets/motion.dart`）：页面切换淡入上滑缩放、列表交错入场、入场弹出、按压回弹、指示器弹性滑动
- `useMaterial3: true` + `ColorScheme.fromSeed` 动态取色（6 种种子色实时联动全 UI）
- 药丸按钮、Card 圆角、ripple 反馈、越界回弹滚动
- 浅色/深色/跟随系统三档主题，持久化
- 首次运行设主密码（强度条 + 可见性切换）、解锁门

### 加密层（与 C# 桌面版字节级兼容）
- 潮汐算法 V4（`TideRng`/`TideChain`/`TidePermute`/`Drift`）—— Dart 逐字节复刻 C# 的 uint/unchecked 语义
- 双重 AES-256-GCM + PBKDF2 600,000 轮
- 完整 TIDE3 封印格式，双向互通验证通过（详见 `../TideLock-Flutter-PoC/`）

### 性能突破（PBKDF2）
| 实现 | 600k 轮耗时 |
|---|---|
| 纯 Dart (pointycastle) | ~1.8s |
| **ffi → OpenSSL (SHA-NI 硬件加速)** | **~130ms（快 13 倍）** |

- 平台自适应：`native` 走 ffi 硬件加速，`web` 自动降级纯 Dart（条件导入），输出恒一致
- 进程内密钥缓存（SHA-256 摘要作 key，明文密码不常驻），二次派生 0ms

## 项目结构

```
lib/
  core/
    tide_core.dart         潮汐算法（RNG/Chain/Permute/Drift）
    tide_crypto.dart       PBKDF2/HMAC/AES-GCM/封印
    fast_pbkdf2.dart       条件分发入口
    fast_pbkdf2_native.dart ffi OpenSSL 硬件加速
    fast_pbkdf2_web.dart   Web 纯 Dart 兜底
    tide_service.dart      加密门面 + 密钥缓存
  data/
    lock_store.dart        加密的锁定数据库
  screens/
    first_run.dart         首次运行设主密码
    home_shell.dart        主壳 NavigationBar
    apps_page.dart         应用列表
    settings_page.dart     设置（主题/取色/安全体检）
    about_page.dart        关于
  theme.dart               Material You 主题
  main.dart                入口 + 解锁门
```

## 构建与运行

```bash
export PATH="/opt/flutter-3.22.3-root/flutter/bin:$PATH"
flutter pub get
flutter run -t lib/main.dart              # 桌面
flutter build web --release               # Web（build/web/）
flutter build linux --release             # Linux（build/linux/x64/release/bundle/）
flutter test                              # 测试
```

## v6.1.0 变更
- **标准 Inno Setup 6 安装包**：改用 Inno Setup 6（中文简体+英文、桌面图标可选、装完可立即启动、无管理员权限安装、lzma2/ultra64 压缩），替代自写安装器。
- 支持 Windows 7 SP1 ~ 11（Flutter 固定 3.22.3 并附带 Win7 PathCch 兼容 DLL）。
- 通过 GitHub Actions `windows-2022` 原生 MSVC 构建，真机窗口像素冒烟测试（非空白断言）后自动发布 Release。

## v6.0.1 变更
- 广告小卡片：跳转图标从左侧移至最右侧，替代原来的 `>`，文案整体靠左排版
- 品牌 LOGO：从 Flutter 内置四条波浪改为自定义 `TideLogo` 三条波浪（零依赖 `CustomPainter`）
- 提供可复用的广告卡片 + LOGO 组件包（`给另一个Agent的组件包.zip`），方便移植到其他 Flutter 应用

## v6.0.0 变更
- **迁移 Flutter 3.22.3 / Dart 3.4.4**：全部 API 适配（`WidgetStateProperty`、`surface`/`surfaceContainerHighest`、`NoSplash`），`flutter analyze` **0 issues**
- **全局去除鼠标 hover 光感**：ThemeData 统一 `NoSplash.splashFactory` + 透明 `hoverColor/highlightColor/overlayColor`，像素级验证悬停 0 变化
- **加载耗时压缩**：
  - 启动：SharedPreferences 与主题偏好并行初始化，首帧直达真实页面（消除 loading 闪屏），实测窗口出现 **143ms**
  - 解锁/初始化：600k PBKDF2 移入后台 `compute` isolate，UI 线程零阻塞；密钥缓存命中 0ms
  - 切页：常驻 `IndexedStack` 瞬时响应，无双页重叠渲染；动效时长整体压缩约 50%
  - ThemeData 按 (seed, brightness) 缓存，避免重复 `ColorScheme.fromSeed` 计算
- **Bug 修复**：FFI native 内存 try/finally 释放、init 并发竞态、TextEditingController 泄漏、异常导致 busy 卡死、区分密码错误/数据损坏、JSON 安全解析
- **关于页**：加入 `cyhnb.de5.net` 可点击广告横幅与「CYH与Hy4.1Flash制作」署名
- **加密回归**：新增 C# 黄金向量测试，确认重构后仍字节级兼容

## 测试状态
- `flutter analyze`：0 error（少量 lint info）
- `flutter test`：全通过（动态取色 + 冒烟）
- `flutter build web` / `flutter build linux`：均成功
- 端到端实测（Xvfb + 真实 Linux 桌面产物）：首次运行设密码 → 解锁 → 主界面 → 设置页，全流程跑通，UI 渲染正常

## 与 C# 桌面版的关系
- **加密格式完全兼容**：双向互通，可互解封印
- **UI 完全重写**：从 Avalonia 手工 Material 风格 → Flutter 官方 Material 3
- **平台能力**：Flutter 版当前实现 UI + 加密 + 数据存储骨架；Windows 原生看门程序、托盘、注册表自启等系统级能力仍需通过 `dart:ffi` + `win32` 逐步接入（路线见 PoC 报告）

> 加密后端、TideService 等都已模块化，后续接入系统级能力不影响已验证的加密核心。

### Windows 兼容性注意（来自桌面版实测教训）
桌面版曾因 installer 以 `dwMajorVersion < 10` 判定兼容版，把普通 Win10 划入 .NET 10 分支，导致 Win10 双击加密项报"不适用于此系统"（.NET 10 仅支持 Win10 LTSC/Enterprise）。已在 v4.2.2 修复：按 `build >= 22000` 区分 Win11，Win7/8/8.1/Win10 统一用 .NET 6。

**Flutter Windows 版为 C++/Win32 原生编译，不依赖 .NET 运行时，天然无此问题。** 后续接入看门 stub/安装器时，也请沿用「按 build 区分系统版本、避免对普通 Win10 使用仅支持 LTSC 的组件」这一规范。
