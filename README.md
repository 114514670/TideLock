# 🔒 TideLock 潮汐应用锁

> Windows 7 ~ Windows 11 全兼容的离线应用锁 · 基于自研「潮汐算法 V3」加密体系
>
> 不是"门上贴封条"式的锁 —— 被锁 EXE 的**文件本体**被完整加密，没有密码，原文件就不存在。

---

## ✨ 特性

- **真实加密锁定**：EXE 本体加密为 `.tidevault` 潮汐封印文件，原位置由 300KB 看门程序驻守
- **自动重锁**：双击被锁应用 → 弹密码窗 → 验证通过自动还原并启动 → 应用退出后**自动重新加密上锁**
- **密码零存储**：不存哈希、不存指纹——密码对错由双重 AES-GCM 认证标签天然判定
- **每应用独立密码** + 管理器主密码（锁定数据库本身也是潮汐加密的）
- **Win7~11 全兼容**：单安装包内置 .NET6（Win7/8/8.1）与 .NET10（Win10/11）双运行环境，安装器自动检测系统选择，**开箱即用、全程离线、无需管理员权限**
- **原生安装器**：纯 C 语言自绘暗色 Fluent 风界面安装向导，含完整卸载

## 🌊 潮汐算法 V3（自研加密栈）

```
明文
 ├─ 潮汐扩散 #1（字节链 + 潮汐置换，自研）
 ├─ AES-256-GCM 第一层（独立派生密钥）
 ├─ 潮汐扩散 #2
 └─ AES-256-GCM 第二层（独立派生密钥）
密文（TIDE3 头 + 双随机 IV）
```

- **密钥派生**：PBKDF2-SHA256 × 600,000 轮 → HMAC 子密钥 × 4（每次开锁现算，不缓存）
- **无后门**：算法不设任何恢复密钥，忘记密码 = 数据不可恢复（设计而非缺陷）
- **跨语言互通**：C# 移植版与 JS 原版经交叉验证**字节级一致**（见 `tests/`）

## 🔄 锁定流程

```
双击被锁 EXE（其实是看门程序）
   ↓ 读注册表定位 TideLock → 拉起解锁窗
输入密码 → PBKDF2 600k 轮派生密钥
   ↓ 密码正确 = 双重 AES-GCM 认证通过
解密 .tidevault → 还原原 EXE → 启动
   ↓ 等待应用退出
重新加密（换新随机 IV）→ 看门复位 → 全程无需人工干预
```

## 📦 构建

需要 Linux（或 WSL）+ .NET SDK 10 + mingw-w64 交叉工具链：

```bash
# 1. 发布 WPF 主程序（双目标框架）
dotnet publish src/TideLock/TideLock.csproj -f net6.0-windows -c Release -r win-x64 --self-contained true -o dist/publish6
dotnet publish src/TideLock/TideLock.csproj -f net10.0-windows -c Release -r win-x64 --self-contained true -o dist/publish10

# 2. 编译原生组件（看门程序 + 安装器）
bash build_native.sh

# 3. 组装单文件安装包
python3 build_package.py
```

## 🧪 算法验证

`tests/` 内含 JS 原版与 C# 移植版的交叉验证工具，同一测试向量下两侧输出（4 把派生密钥、潮汐扩散、双 AES-GCM 密文）**逐字节一致**：

```bash
node tests/verify.js tests/vector.json                        # JS 侧输出 verify_out.json
dotnet run --project tests/TideVerify.csproj tests/vector.json # C# 侧输出 verify_out_cs.json
```

## 📁 目录结构

```
src/TideLock/            WPF 主程序（潮汐算法 C# 移植 + 暗色 Fluent UI）
  ├─ TideCore.cs           潮汐 V3 核心（跨语言已验证）
  ├─ TideVault.cs          文件封印格式（TLF）
  ├─ LockStore.cs          主密码加密数据库
  ├─ LockEngine.cs         上锁/解锁/重锁流程
  └─ AppScanner.cs         应用扫描（lnk 解析 + 图标提取）
src/TideLock.Native/
  ├─ stub/                 看门程序（纯 Win32 C，300KB）
  └─ installer/            原生安装器（自绘 UI + miniz 解压）
tests/                     跨语言交叉验证
```

## ⚖️ 许可证

[CC BY-NC-SA 4.0](./LICENSE)（署名-非商业性使用-相同方式共享 4.0 国际）

- ✅ 个人学习、研究、非商业使用
- ❌ **禁止商用**（未获得作者另行授权）
- 🔄 **二次修改必须以相同协议开源**

## 📌 已知边界

- 单个 EXE 上限 512MB（封印为全内存加密）
- 看门进程被强杀时应用停留在已解锁状态，需重新上锁（本地信任模型边界）
- 杀软可能对"EXE 覆盖替换"行为告警，属预期行为，请自行添加信任

---

由 **某人** 设计实现 · 潮汐算法为个人自研加密体系
