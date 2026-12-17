# 🔒 TideLock 潮汐应用锁

> Windows 7 ~ Windows 11 全兼容的离线应用/文件锁 · 基于自研「潮汐算法 V4」加密体系
>
> 不是"门上贴封条"式的锁 —— 被锁文件的**本体**被完整加密，没有密码，原文件就不存在。

---

## ✨ 特性

- **真实加密锁定**：EXE / 任意文件本体加密为 `.TideLock` 潮汐封印文件，原位置由轻量看门程序驻守
- **自动重锁**：打开被保护的应用 → 弹密码窗 → 验证通过自动还原并启动 → 应用退出后**自动重新加密上锁**
- **密码零存储**：不存哈希、不存指纹——密码对错由双重 AES-GCM 认证标签天然判定
- **每应用独立密码** + 管理器主密码（锁定数据库本身也是潮汐加密的）
- **系统应用列表**：自动扫描已安装应用；也可直接把任意文件加入保护（无大小上限）
- **Windows 7 ~ 11 全兼容**：安装包内置 .NET 6（Win7/8/8.1）与 .NET 10（Win10/11）双运行环境，自动检测系统选择，**开箱即用、全程离线**
- **Material You 界面**：Avalonia + MD3 自绘界面、自定义标题栏、全局动效（失败自动回退系统标题栏）
- **原生安装器**：纯 C 自绘 MD3 界面安装向导，含完整卸载

## 🌊 潮汐算法 V4（自研加密栈，含 V4_KV 密钥派生）

```
明文
 ├─ 潮汐扩散 #1（字节链 + 潮汐置换，自研）
 ├─ AES-256-GCM 第一层（独立派生密钥）
 ├─ 潮汐扩散 #2
 └─ AES-256-GCM 第二层（独立派生密钥）
密文（TIDE 头 + 双随机 IV）
```

- **密钥派生**：V4_KV + PBKDF2-SHA256 × 600,000 轮 → HMAC 子密钥 × 4（每次开锁现算，不缓存）
- **无后门**：算法不设任何恢复密钥，忘记密码 = 数据不可恢复（设计而非缺陷）
- **跨语言互通**：C# 移植版与 JS 原版经交叉验证**字节级一致**（见 `tests/`）

## 🔄 锁定流程

```
打开被保护的应用（其实是看门程序）
   ↓ 读注册表定位 TideLock → 拉起解锁窗
输入密码 → V4_KV + PBKDF2 600k 轮派生密钥
   ↓ 密码正确 = 双重 AES-GCM 认证通过
解密 .TideLock → 还原原文件 → 启动
   ↓ 等待应用退出（含托盘/启动器场景）
重新加密（换新随机 IV）→ 看门复位 → 全程无需人工干预
```

## 📦 构建

Windows + .NET SDK 10 + MinGW-w64：

```powershell
# 1. 主程序（双目标框架）
dotnet build src\TideLock.Avalonia\TideLock.csproj -c Release

# 2. 原生组件（看门程序 + 安装器，见 build_native.sh）
windres src\TideLock.Native\stub\stub.rc -O coff -o src\TideLock.Native\stub\stub.res.o
gcc -municode -mwindows -O2 -s -static -o dist\stub_template.exe src\TideLock.Native\stub\stub.c src\TideLock.Native\stub\stub.res.o

# 3. 组装单文件安装包
python build_package.py --base-payload payload.zip --out "潮汐应用锁安装程序 v4.2.1.exe"
```

## 📁 目录结构

```
src/TideLock.Avalonia/       Avalonia 主程序（MD3 UI + 潮汐算法 C# 移植）
  ├─ TideCore.cs              潮汐 V4 核心（跨语言已验证）
  ├─ TideVault.cs             文件封印格式（.TideLock）
  ├─ LockStore.cs             主密码加密数据库
  ├─ LockEngine.cs            上锁/解锁/重锁流程
  ├─ GuardWindow.axaml        解锁窗（键盘输入 + 不确定进度条）
  └─ AppScanner.cs            应用扫描 + 图标提取
src/TideLock.Native/
  ├─ stub/                    看门程序（纯 Win32 C）
  └─ installer/               原生安装器（自绘 UI + miniz 解压）
tools/                        图标生成等构建工具
tests/                        跨语言交叉验证
```

## ⚖️ 许可证

[CC BY-NC-SA 4.0](./LICENSE)（署名-非商业性使用-相同方式共享 4.0 国际）

- ✅ 个人学习、研究、非商业使用
- ❌ **禁止商用**（未获得作者另行授权）
- 🔄 **二次修改必须以相同协议开源**

## 📌 已知边界

- 看门进程被强杀时应用停留在已解锁状态，重新打开 TideLock 会自动恢复保护
- 杀软可能对"文件覆盖替换"行为告警，属预期行为，请自行添加信任
- 启动器打包的应用（如部分 Python 打包器）无法精确等待其全部子进程，解锁窗最多 3 秒自动关闭，重新封装由后台完成

---

由 **陈某人** 设计实现 · 潮汐算法为个人自研加密体系
