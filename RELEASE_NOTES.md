# Oxygen Launcher Core 2.1.0

基岩版（MCBE）从「能启动」升级为**两条独立路径的完整启动器核心**：商店 UWP 原版走系统激活，GDK / 解包便携版直接运行游戏主程序并可注入加载器。Java 版能力全部保留，基岩版链路与 Java 版完全独立，互不影响。

## 亮点

### 1. 两条启动分支，自动选择

- **商店 UWP 原版**：不直接跑 exe，走 Windows App Activation（`explorer.exe shell:AppsFolder\<AppUserModelId>`），环境与权限由商店运行时管控；Mod 注入难度高，加载器部署会明确拒绝。
- **GDK / 解包便携隔离版**：直接运行游戏主程序；部署加载器后优先启动 `bedrock_server_mod.exe`。
- 分支由 `BedrockVersion.Kind` 决定，调用方不需要自己判断 UWP / GDK。

### 2. 识别阶段：Appx 包查询与形态分类

- `Get-AppxPackage` 优先（可拿到 PackageFamilyName / SignatureKind / IsDevelopment），失败退回 `WindowsApps` 目录扫描。
- 按 `AppxManifest.xml` 的 `TargetDeviceFamily` 判定：`Windows.Universal` = 旧 UWP，`Windows.Desktop` / `Windows.Xbox` = 新 GDK；读不到时按包名启发式判断。
- 只读不修改系统，输出 `CanActivate` 等结构化信息，前端可直接渲染。

### 3. 核心自持版本清单，四级降级

清单与加载器地址**全部由核心内置**，用户除 `client_id` / 第三方 API Key / 用户 token 外无需填写任何地址：

| 层级 | 来源 | 说明 |
|---|---|---|
| 1 | 远程清单 | 本仓库 `bedrock-manifest.json`，随版本发布更新 |
| 2 | 本地缓存 | `<bedrock>/manifest.json` |
| 3 | 内置清单 | 编译进程序集，离线兜底 |
| 4 | 本机合成 | 自动合并已安装 / 已导入版本 |

全程不抛异常；`bedrockManifestUrl` / `bedrockLipUrl` / `bedrockBLoaderUrl` 仅作为覆盖项，留空即使用核心默认值。

### 4. 隔离便携实例

- `msixbundle` / `.msix` / `.appx` / `.zip` 可直接解包到 `<bedrock>/instances/<名称>`，bundle 自动挑当前架构子包。
- 同一版本号可以创建多个实例，各自拥有独立 `mods` / `config` / `logs`，与商店版互不干扰。
- 版本号优先从 `AppxManifest.xml` 读取，无需手动指定。

### 5. 账号与 Xbox 票据

- 设备码登录：Entra → Xbox Live → XSTS → Minecraft 多人游戏证书链，`client_id` 只从配置读取，核心无内置凭据。
- refresh_token 与 XSTS 票据使用 Windows DPAPI（CurrentUser）加密落盘到 `<bedrock>/auth`。
- `EnsureCredentialsAsync` 依次尝试内存缓存 → refresh_token 静默刷新 → 未过期 access_token，全部失效才抛 `reauth_required`；`launch` 前自动调用，保证启动时票据有效。
- 换票 XUID 与已保存账号不一致时拒绝，避免串号。版权校验由游戏本身完成，核心不伪造权限。

### 6. 加载器注入（事务式）

- 支持 LeviLamina（lip 自动安装）与 BLoader；工具地址与 lip 包标识全部核心内置，BLoader 无 zip 来源时自动改用 lip 安装。
- 流程：校验目录（存在 `Minecraft.Windows.exe` 且可写）→ 备份游戏根目录文件到 `<bedrock>/backup/<版本-时间>` → 安装 → 成功提交（同版本保留 3 份备份）/ 失败恢复备份并删除新增文件。
- `mods` / `config` / `resource_packs` 不参与事务，**用户数据在任何情况下都不会被破坏**。

### 7. CLI

```
bedrock detect-packages     列出 Microsoft.Minecraft* Appx 包及包形态
bedrock manifest-refresh    刷新清单（远程 → 本地缓存 → 内置清单）
bedrock import-instance     解包安装包到独立实例目录
bedrock deploy-loader       部署 LeviLamina / BLoader（--loader levi|bloader）
bedrock login-device        设备码登录
bedrock account / logout    检查票据 / 清除账号
bedrock launch              启动（自动刷新票据）并解析崩溃日志
```

## 其他

- 版本号统一提升到 2.1.0（`Oxygen` / `Oxygen.Cli` / 发布工作流）。
- README 新增 2.1.0 更新摘要、基岩版完整链路说明、内置清单来源表。
- 编译 0 警告 0 错误；`bedrock list` / `manifest-refresh` 已在零配置下验证（远程清单可拉取，断网自动回落内置清单）。

## 兼容性

- 目标框架不变：.NET Framework 4.8；Java 版 API 无破坏性变更。
- 新增配置项均有默认值，旧 `config.json` 可直接使用。
