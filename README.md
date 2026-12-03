# Oxygen Launcher Core

Minecraft Java 版 + 基岩版（MCBE）启动器核心库（.NET Framework 4.8）。目标只有一个：**客户端只需要写前端交互页面和少量与 core 的交互**。

安装、启动、内存分配、崩溃诊断、模组/光影/材质/整合包拉取、实例管理、Mod 预校验、Java 自动下载，以及基岩版的下载/登录/启动全部由核心完成，并且所有结果都是结构化对象，可直接 JSON 序列化丢给前端展示。

---

## 特性

| 能力 | 说明 |
|---|---|
| 原版安装 | 版本清单解析、继承链合并、libraries/natives/assets 下载，支持 BMCLAPI 镜像与并发分块下载 |
| 账号登录 | 微软设备码 OAuth → XBL → XSTS → Minecraft 换票；远程连接（aka.ms/remoteconnect）回填登录；离线登录；`refresh_token` 用 DPAPI 加密落盘 |
| 加载器 | Fabric / Quilt / Forge / NeoForge / OptiFine 一键安装，自动生成可启动版本 |
| 启动 | 规则（rules）求值、参数模板替换、`${...}` 占位符、日志配置注入、版本隔离 |
| 内存自动分配 | 按物理内存 + Java 32/64 位 + 游戏版本 + 模组数量自动给出 `-Xms/-Xmx` |
| 崩溃诊断 | 日志/崩溃报告正则规则库，输出原因 + 解决方案 + 日志证据 + 置信度 |
| 内容拉取 | Modrinth 搜索/详情/版本/下载，CurseForge 搜索/下载 |
| 整合包 | `.mrpack`（Modrinth）与 `.zip`（CurseForge）解包安装，自动识别加载器与游戏版本 |
| 配置 | `<mc>/Oxygen/config.json`，Java 选择、版本隔离、下载源、内存上限等 |
| 网络代理 | 系统代理自动读取 / 关闭 / 自定义 HTTP 代理，统一下发给下载器与认证链路 |
| 认证中转 | 微软认证端点可改写为国内中转地址（path 或 query 模式），应对超时 |
| 实例模型 | 每个实例独立目录与配置：Java 路径、JVM 参数、游戏参数、环境变量、内存、预校验策略 |
| Mod 预校验 | 启动前扫描 `mods`，解析 Fabric/Quilt/Forge/NeoForge 元数据，检测缺失前置与 Mod ID 冲突 |
| Java 自动下载 | 解析 Mojang 官方 runtime 清单，按组件匹配下载并解压到 `runtime/`，安装后校验 |
| 基岩版 MCBE | Appx 包识别（UWP / GDK）、核心自持版本清单（远程 + 本地缓存 + 内置离线清单 + 本机合成）、隔离便携版与独立实例、加载器注入（LeviLamina / BLoader，事务式）、设备码账号票据、双分支启动与崩溃日志解析 |

核心**不硬编码任何密钥**：CurseForge API Key 只从配置文件或环境变量 `CURSEFORGE_API_KEY` 读取；微软登录只用公开的 Azure 应用 `client_id`（见下节），不存在任何 client_secret，用户令牌全部在运行时产生。除 `client_id` / 第三方 API Key / 用户 token 外，清单地址与加载器地址全部由核心内置，用户无需填写。

---

## 2.1.0 更新摘要

- **基岩版两条独立路径**：商店 UWP 原版（Windows App Activation 激活）与 GDK / 解包便携隔离版（直接运行 exe），由 `BedrockVersion.Kind` 自动分支，调用方无需判断。
- **包识别**：`Get-AppxPackage` 优先、`WindowsApps` 扫描兜底，按 `TargetDeviceFamily` 区分旧 UWP 与 GDK，输出 `CanActivate` 等结构化信息。
- **核心自持清单**：远程清单（本仓库 `bedrock-manifest.json`）→ 本地缓存 → 编译进程序集的内置清单 → 本机已装版本合成，四级降级永不抛异常，离线可用。
- **独立实例**：`msixbundle` 可直接解到 `<bedrock>/instances/<名称>`，同一版本号可有多个实例，各自独立 `mods/config/logs`，与商店版互不干扰。
- **账号票据**：设备码登录 → Entra → XBL → XSTS → 多人证书链；refresh_token 与 XSTS 票据用 DPAPI 加密落盘，`EnsureCredentialsAsync` 启动前自动保证有效。
- **加载器注入**：LeviLamina / BLoader 事务式部署——校验 → 备份 → 安装 → 提交/回滚，`mods/config` 不参与事务；地址与 lip 包标识全部核心内置。
- **新配置项**：`bedrockLipUrl` / `bedrockBLoaderUrl`（覆盖项，留空即用核心默认）。

---

## 构建

```powershell
dotnet build src/Oxygen.Cli/Oxygen.Cli.csproj -c Release
```

产物：

- `src/Oxygen/bin/Release/net48/Oxygen.dll` —— 核心库
- `src/Oxygen.Cli/bin/Release/net48/Oxygen.Cli.exe` —— 命令行工具（也可当作调试/验收工具）

依赖仅 `Newtonsoft.Json`。

---

## 快速上手（C#）

```csharp
using Oxygen;

var client = new OxygenClient(new LauncherOptions
{
    MinecraftDirectory = @"D:\Game\.minecraft",
    // JavaExecutable = @"C:\Java\jdk17\bin\javaw.exe", // 不填则自动探测
});

// 1. 安装原版
await client.InstallAsync("1.20.1", downloadAssets: true, progress);

// 2. 安装加载器（可选）
var versionId = await client.Loaders.InstallAsync(LoaderType.Forge, "1.20.1", "47.2.0", progress);

// 3. 查内存建议（给设置页的滑块用）
var mem = client.RecommendMemory(versionId);   // mem.MinMb / mem.MaxMb / mem.JvmArgs / mem.Explanation

// 4. 启动并拿到可监控会话
var session = await client.LaunchGameAsync(new LaunchSettings
{
    VersionId = versionId,
    PlayerName = "Steve",
    MinMemoryMb = mem.MinMb,
    MaxMemoryMb = mem.MaxMb,
});

session.OutputReceived += line => Console.WriteLine(line);
var report = await session.ExitTask;          // 退出后自动诊断
if (report.Crashed) Console.WriteLine(report.Diagnosis.ToText());
```

### 启动失败也要能诊断

```csharp
try
{
    await client.LaunchAsync(settings, true, progress);
}
catch (Exception ex)
{
    var diag = client.Explain(ex, settings.VersionId);  // 统一转成 DiagnosisResult
    Console.WriteLine(diag.ToText());
}
```

---

## 网络代理与认证中转（2.0.0）

代理统一走 `ProxySettings`，下载器与认证链路共用同一套 handler，保证「下载能通、登录也能通」。

```csharp
var options = new LauncherOptions
{
    // 三选一：
    Proxy = ProxySettings.System(),                       // 读取系统代理（默认）
    // Proxy = ProxySettings.None(),                      // 直连
    // Proxy = ProxySettings.Custom("http://127.0.0.1:7890"),  // 自定义，可带用户名密码

    // 认证接口中转：把微软/Xbox 端点改写为你的中转地址
    AuthEndpoints = AuthEndpoints.Default().WithRelay("https://relay.example.com", "path"),
};
```

`AuthEndpoints` 只做地址替换，不携带任何密钥；中转服务由使用方自行部署。CLI 也支持：`--proxy http://127.0.0.1:7890`、`--relay https://relay.example.com`。

---

## 实例模型（2.0.0）

每个实例拥有独立目录、独立 Java 路径、独立 JVM/游戏参数、独立环境变量与内存设置，互不干扰。

```csharp
var inst = client.Instances.Create("1.20.1 生存", "1.20.1", loader: "fabric");

inst.Config.JavaPath = @"C:\Java\jdk21\bin\javaw.exe";
inst.Config.JvmArgs = "-XX:+UseG1GC -XX:+ParallelRefProcEnabled";
inst.Config.GameArgs = "--fullscreen";
inst.Config.MaxMemoryMb = 8192;
inst.Config.Environment["JAVA_TOOL_OPTIONS"] = "-Dfile.encoding=UTF-8";
inst.Config.Preflight = "block";      // off / warn / block
inst.Save();

var session = await client.LaunchInstanceAsync(inst.Id, account);
```

实例目录结构：`<instances>/<id>/` 下含 `instance.json`、`mods/`、`config/`、`saves/`、`resourcepacks/` 等。`client.Instances` 提供 `List / Create / Delete / Duplicate / Get`。

---

## Mod 预校验（2.0.0）

启动前完全离线扫描 `mods` 目录，解析 `fabric.mod.json` / `quilt.mod.json` / `mods.toml` / `mcmod.info`，检测：

- **缺失前置**：依赖了不存在于 `mods` 中的 Mod ID；
- **ID 冲突**：多个文件声明同一个 Mod ID（通常是重复安装或版本混装）。

```csharp
var result = client.PreflightMods(settings);   // 或 ModPreflight.Run(options, modsDir, loader)
if (result.HasErrors) Console.WriteLine(result.ToText());
```

`LaunchSettings.PreflightMode` 为 `Block` 时，存在错误会直接抛出异常中止启动；`Warn` 仅提示。

---

## Java 自动下载（2.0.0）

对接 Mojang 官方 runtime 清单，按目标主版本选择组件（如 `java-runtime-gamma`），下载分文件、解压到 `runtime/`，并校验安装结果。

```csharp
var result = await client.Java.EnsureAsync(21, progress);   // 已存在则直接复用
Console.WriteLine(result.ToText());                          // 含安装路径与版本
```

CLI：`Oxygen.Cli java-download 21`。

---

## 基岩版 MCBE（2.0.0 → 2.1.0 完整链路）

与 Java 版完全独立的一条链路，入口为 `client.Bedrock`。

```csharp
// 1. 识别阶段：查询系统 Appx 包，区分旧 UWP（Microsoft.MinecraftUWP）与新 GDK 包
foreach (var pkg in client.Bedrock.DetectPackages())
    Console.WriteLine(pkg.ToText());   // 版本  Kind(Uwp/Gdk)  包名  安装目录

// 2. 版本清单（远程可配 → 本地缓存 <bedrock>/manifest.json → 本机已装版本合成，离线也可用）
var manifest = await client.Bedrock.RefreshManifestAsync(progress);

// 3. 隔离便携版：下载解包，或把本地 msixbundle 解到独立实例目录（与商店版互不干扰）
var version = await client.Bedrock.InstallByVersionAsync("1.21.50.07", progress);
var instance = client.Bedrock.ImportPackageToInstance(@"D:\pkg\Minecraft-1.21.50.msixbundle", "生存服");

// 或导入已安装的商店版（只登记路径，不复制文件）
var store = client.Bedrock.ImportStore(@"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_...");

// 4. 账号鉴权：设备码登录 → Entra → XBL → XSTS → 多人游戏证书链，票据加密缓存并自动刷新
var cred = await client.Bedrock.Accounts.LoginAsync(progress);
var valid = await client.Bedrock.Accounts.EnsureCredentialsAsync();   // 启动前保证票据有效

// 5. 加载器注入（仅隔离版）：LeviLamina（lip 自动安装）或 BLoader，事务式安装 + 失败回滚
var result = client.Bedrock.DeployLoader(instance,
    new BedrockLoaderOptions { Kind = BedrockLoaderKind.LeviLamina });

// 6. 按包类型启动并监控；退出后自动解析日志
var session = client.Bedrock.Launch(instance, new BedrockLaunchSettings { Silent = false });
var diagnosis = await session.ExitTask;
Console.WriteLine(diagnosis.ToText());
```

两条启动分支由 `BedrockVersion.Kind` 自动选择，调用方不需要重复判断：

- **商店 UWP 版**：不直接跑 exe，走 Windows App Activation（`explorer.exe shell:AppsFolder\<AppUserModelId>`），环境与权限由商店运行时管控；Mod 注入难度高，`DeployLoader` 会直接拒绝。
- **隔离 GDK / 解包便携版**：直接运行游戏主程序（加载器部署后会优先启动 `bedrock_server_mod.exe`）。

崩溃解析读取商店版日志目录（`%LOCALAPPDATA%\Packages\Microsoft.MinecraftUWP_8wekyb3d8bbwe\LocalState\logs`），匹配内存不足、断言失败、附加包错误、图形设备、网络等特征并给出解决方案。

### 加载器部署（事务式）

`BedrockLoaderManager.Deploy` 的流程：先校验目录（必须有 `Minecraft.Windows.exe` 且可写）→ 准备工具（`lip.exe` 或 BLoader 包）→ 备份游戏根目录文件到 `<bedrock>/backup/<版本-时间>` → 执行部署 → 成功则提交（同版本最多保留 3 份备份），失败则恢复备份并删除新增文件。

`mods` / `config` / `resource_packs` 等目录不参与事务，因此用户数据在任何情况下都不会被破坏。加载器工具地址由核心内置（lip / LeviLamina / BLoader），`bedrockLipUrl` / `bedrockBLoaderUrl` 仅用于覆盖；`--no-network` 可强制离线（此时需自备 `lip.exe` 或本地 BLoader 包）。

### 账号与票据

`BedrockAccountService` 负责设备码登录、票据交换、缓存与刷新：

- `login-device` 走完整设备码流（client_id 取自 `authClientId`，核心无内置凭据）；
- refresh_token 与 XSTS 票据都用 Windows DPAPI（CurrentUser）加密落盘，位置在 `<bedrock>/auth/`；
- `EnsureCredentialsAsync` 依次尝试内存缓存 → refresh_token 静默刷新 → 未过期 access_token，全部失效时抛 `reauth_required`；
- 启动前调用一次即可保证账号票据有效；版权校验由游戏本身完成，核心不伪造权限。

### 没有微软商店怎么办

基岩版 Windows 客户端官方只通过 Microsoft Store 分发，没有公开的下载清单接口。因此核心提供三条**都不需要商店**的路径：

| 方式 | 用法 | 说明 |
|---|---|---|
| 本地安装包 | `bedrock install-package <文件> [版本]` / `bedrock import-instance <文件> <实例名>` | 支持 `.msix` / `.appx` / `.msixbundle` / `.appxbundle` / `.zip`；bundle 会自动挑当前架构的子包；版本号优先从 `AppxManifest.xml` 读取 |
| 直链下载 | `bedrock install-url <直链> [版本] [--sha256]` | 先下载到 `<bedrock>/cache`，再按上面的规则解包 |
| 已有安装 | `bedrock detect` / `bedrock detect-packages` / `bedrock import-store <目录>` | 优先 `Get-AppxPackage`，失败时退回 `WindowsApps` 目录扫描；只登记路径不复制文件 |

安装包可从官方商店页面抓到的 `.msixbundle` 链接、或你自己合法获取的包体获得；核心不内置任何商店签名，也不做绕过授权的事。

### 内置清单（核心自己提供）

清单、加载器地址全部由核心提供，**用户不需要填写任何 URL**：

| 来源 | 由谁提供 | 说明 |
|---|---|---|
| 远程清单 | 核心（本仓库 `bedrock-manifest.json`） | 默认地址编译在核心内，随仓库发布更新 |
| 内置清单 | 核心（编译进程序集） | 远程不可用且无缓存时使用，保证离线也能列出已知版本 |
| 本机合成 | 核心 | 自动合并本机已装/已导入的版本 |
| lip / LeviLamina / BLoader | 核心（`BedrockManifestDefaults`） | lip 自动下载，LeviLamina 与 BLoader 通过 lip 包标识安装 |

解析顺序：远程清单 → 本地缓存 `<bedrock>/manifest.json` → 内置清单 → 本机已装版本，全程不抛异常。配置项 `bedrockManifestUrl` / `bedrockLipUrl` / `bedrockBLoaderUrl` 只是**覆盖手段**，留空即使用核心默认值，不影响使用。

`bedrock install <版本>` 在清单条目没有下载地址时，会自动检查本机商店版是否同版本并直接登记；仍然没有时才提示改用 `install-url` / `install-package`（这是兜底，不是使用前提）。

CLI：`Oxygen.Cli bedrock list|install|install-package|install-url|import-instance|detect|detect-packages|manifest-refresh|import-store|installed|deploy-loader|login|login-device|account|logout|launch|crash`。

---

## 登录

核心**不含任何凭据**。登录唯一需要外部提供的是**公开的 Azure 应用 `client_id`**——它不是密码、不是密钥，可以放心写进客户端代码或配置文件；用户令牌全部在运行时通过 OAuth 交换得到，本仓库与二进制里没有任何 token / secret。

### 一次性准备：注册 Azure 应用

1. 打开 <https://portal.azure.com> → Microsoft Entra ID → 应用注册 → 新注册
2. 账户类型选「个人 Microsoft 账户以及任何组织目录中的账户」
3. 记下「应用程序(客户端) ID」，写进 `<mc>/Oxygen/config.json`：

```json
{ "authClientId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx" }
```

也可以用命令行或单次参数覆盖：

```powershell
Oxygen.Cli config set authClientId <client_id>
Oxygen.Cli login --client-id <client_id>
```

4. 该应用只需允许「公共客户端流」（设备码流程不需要 client_secret，也不需要回调地址）

### 设备码登录（推荐：无回调、程序内不接触密码）

```csharp
var challenge = await client.StartMicrosoftLoginAsync();
// 前端展示 challenge.ToText()：UserCode（如 ABCD-EFGH）+ VerificationUri
Console.WriteLine(challenge.ToText());

var account = await client.CompleteMicrosoftLoginAsync(challenge, progress);
// account.Name / Uuid / AccessToken / Xuid / SkinUrl / ExpiresAtUtc
```

一步到位版本 `await client.LoginAsync(progress)`；前端只需把 `progress` 里的文案显示出来。

### 远程连接登录（第二种方式：aka.ms/remoteconnect）

不轮询、不等待，浏览器登录完成后把地址栏内容粘回来即可。适合设备码流程被网络/代理阻断，或用户更习惯网页登录的情况。

```csharp
var session = client.StartRemoteConnectLogin();   // 自动拉起浏览器
// session.LandingUri  = https://aka.ms/remoteconnect
// session.AuthorizeUri = 授权地址（登录后地址栏会带 code=…）
Console.WriteLine(session.ToText());

var account = await client.CompleteRemoteConnectLoginAsync(pastedUrlOrCode);
```

`CompleteRemoteConnectLoginAsync` 接受三种回填形式，都会自动解析：

- 完整回调地址 `https://login.live.com/oauth20_desktop.srf?code=M.R3_BAY.xxx&lc=1033`
- 只含参数片段 `code=M.R3_BAY.xxx&lc=1033`
- 裸授权码 `M.R3_BAY.xxx`

命令行：

```powershell
Oxygen.Cli login --remote                      # 打印地址 + 拉起浏览器 + 粘贴回填
Oxygen.Cli login --remote --code "<地址>"      # 免交互
Oxygen.Cli login --remote --no-browser         # 只打印地址，不拉浏览器
```

两种方式共用同一个公开 `client_id`，登录成功后都会走同一条 XBL/XSTS/Minecraft 换票链，落盘与静默续期行为完全一致。

### 静默登录（下次启动免登录）

```csharp
var account = await client.LoginSilentAsync();  // 用本地 refresh_token 换新 access_token
account.ApplyTo(settings, versionId);           // 自动填 PlayerName / Uuid / AccessToken
```

token 被撤销或过期时抛 `AuthException`，重新走一次设备码即可。

### 离线登录

```csharp
var account = client.LoginOffline("Steve");  // UUID = MD5("OfflinePlayer:" + name)，与官方离线模式一致
```

### 存取与安全

- 账号文件 `<mc>/Oxygen/accounts.json`，Windows 下标记为隐藏文件
- `refresh_token` 默认用 **DPAPI（CurrentUser）** 加密；不可用时降级为明文（文件仍隐藏）
- `client.Logout()` 删除账号文件并清空 `CurrentAccount`
- `client.CurrentAccount` / `client.AccountChanged` 供 UI 绑定
- 未配置 `authClientId` 时，登录接口会抛出明确的错误提示，而不是静默失败

命令行验收：

```powershell
Oxygen.Cli login                    # 设备码流程
Oxygen.Cli login --remote           # 远程连接流程 (aka.ms/remoteconnect)
Oxygen.Cli login --offline Steve    # 离线
Oxygen.Cli login --silent           # 静默续期
Oxygen.Cli whoami [--json]
Oxygen.Cli logout
Oxygen.Cli launch 1.20.1 --account  # 用已保存账号启动
```

---

## 内存自动分配

`MemoryAdvisor` 综合考虑：

- 物理内存总量与可用量（Windows `GlobalMemoryStatusEx` / Linux `/proc/meminfo`）
- Java 位数（32 位堆上限约 1G，64 位才放开）
- 游戏版本所需 Java 主版本
- 模组数量（越多越往上加）

返回 [MemoryRecommendation](file:///d:/新建文件夹/net48launchercore/src/Oxygen/MemoryAdvisor.cs#L12-L30)：

```json
{
  "MinMb": 2048,
  "MaxMb": 6144,
  "TotalPhysicalMb": 16384,
  "AvailablePhysicalMb": 9000,
  "JavaBitness": 64,
  "ModCount": 120,
  "RequiredJava": 17,
  "JvmArgs": "-Xms2048M -Xmx6144M",
  "Explanation": "...",
  "Notes": ["..."]
}
```

配置文件中 `autoMemory=false` 时按保守上限处理；`minMemoryMb` / `maxMemoryMb` 可强制覆盖自动结果。

---

## 崩溃诊断

[CrashAnalyzer](file:///d:/新建文件夹/net48launchercore/src/Oxygen/Diagnostics/CrashAnalyzer.cs) 基于日志行正则规则库，按优先级命中，覆盖：

- Java 版本不匹配（`UnsupportedClassVersionError`、`requires Java 17` 等）
- 内存不足（`OutOfMemoryError`、`Java heap space`、`GC overhead`）
- 模组冲突（`Duplicate mods`、`Mod file ... is missing`、mixin 冲突）
- 缺失前置（`Missing or unsupported mandatory dependencies`、`requires ... which is missing`）
- 图形驱动 / OpenGL、资源包错误、Forge/NeoForge 安装损坏等

输出 [DiagnosisResult](file:///d:/新建文件夹/net48launchercore/src/Oxygen/Diagnostics/DiagnosisResult.cs#L8-L46)，可直接序列化：

```json
{
  "RuleId": "java_mismatch",
  "Category": "java_mismatch",
  "Title": "Java 版本不匹配",
  "Cause": "游戏需要 Java 17，当前为 Java 8",
  "Solutions": ["安装并选择 Java 17", "在配置中设置 javaMajor=17"],
  "Evidence": ["java.lang.UnsupportedClassVersionError: ..."],
  "Confidence": "high",
  "Matched": true,
  "LogPath": "...\\logs\\oxygen-2026-12-02.log",
  "ReportPath": "...\\Oxygen\\reports\\crash-....txt",
  "ShareHint": "如需寻求帮助，请发送游戏运行日志文件（Oxygen 报告中包含完整日志），不要只发送窗口截图——截图无法定位问题。"
}
```

**未命中任何特征时**也会输出可执行的排查路径（`Title` 为「未知原因导致崩溃」，但仍有 `Cause`、`Solutions` 与证据），并且**所有结果都携带 `ShareHint`**：求助必须发送日志，不接受只发窗口截图。

配套 API：

- `client.AnalyzeLastCrash(versionId)` —— 分析上次运行留下的 `latest.log` / `crash-reports`
- `client.ExportLastCrashReport(versionId)` —— 导出可整体分享的诊断报告，返回文件路径
- `client.Explain(ex, versionId)` —— 把启动前异常转成统一诊断结果

---

## 模组 / 光影 / 材质 / 整合包

[ModrinthClient](file:///d:/新建文件夹/net48launchercore/src/Oxygen/Mods/ModrinthClient.cs) 无需 API Key。

### 搜索

```csharp
var hits = await client.Modrinth.SearchAsync(
    query: "sodium",
    projectType: "mod",                        // mod | shader | resourcepack | modpack | datapack
    loaders: new[] { "fabric" },               // fabric/forge/neoforge/quilt/iris/optifine
    gameVersions: new[] { "1.20.1" },
    sortBy: "downloads",                       // relevance | downloads | follows | newest | updated
    offset: 0, limit: 20, ct);
```

每个 `ModrinthProject` 都带齐展示字段：`Title`、`Description`（简介）、`VersionRangeShort`、`Loaders`、`IconUrl`、`PublishedText`、`Downloads`。

### 详情（详情页一次拿全）

```csharp
var info = await client.Modrinth.GetProjectInfoAsync("sodium", loader: "fabric", gameVersion: "1.20.1", ct);
// info.Description / info.Body / info.Gallery / info.VersionRange / info.Loaders
// info.PublishedText / info.Versions（版本列表，含加载器与发布日期）
Console.WriteLine(info.ToText());
```

### 版本范围规则

`VersionRanges.Format` 生成用户要求的三种形态：

| 情况 | 输出 |
|---|---|
| 只有单版本 | `1.21.4` |
| 同系列多补丁 | `1.20.x` |
| 连续覆盖到最新正式版 | `1.16.3+` |
| 跨系列不连续 | `1.16.3-26.3` |

快照（`-pre1` / `-rc-2`）会被剔除，不会污染范围文本。

### 加载器规范化

`LoaderNames` 统一别名与大小写，展示为 `Fabric` / `Forge` / `NeoForge` / `Quilt` / `Iris` / `OptiFine`；
搜索结果中缺失的加载器（如整合包）会自动通过批量接口补齐。

### 下载安装

```csharp
await client.Modrinth.InstallAsync("sodium", "fabric", "1.20.1", versionId: null, progress, ct);
```

按 `project_type` 自动落目录：`mods` / `shaderpacks` / `resourcepacks` / `modpacks` / `datapacks`，下载后校验 sha1。

### 整合包

```csharp
var pack = await client.Modpacks.InstallAsync(@"D:\pack.mrpack", @"D:\instances\mypack", progress, ct);
// pack.Name / pack.MinecraftVersion / pack.Loader / pack.LoaderVersion / pack.InstanceDir
```

---

## 配置

路径：`<mc>/Oxygen/config.json`

| 键 | 说明 |
|---|---|
| `downloadSource` | `official` / `bmclapi`（默认）/ `custom` |
| `customMirror` | 自定义前缀替换表 |
| `versionIsolation` | 版本隔离，每个版本独立游戏目录 |
| `javaPath` | 全局 Java 路径 |
| `javaByVersion` | 按版本指定 Java |
| `javaMajor` | 强制 Java 主版本（8/11/17/21…） |
| `curseForgeApiKey` | 由用户填写，核心不硬编码 |
| `authClientId` | 微软登录用的 Azure 应用 client_id（公开标识，核心不硬编码） |
| `maxDownloadThreads` / `maxParallelDownloads` | 并发控制 |
| `versionManifestUrl` | 版本清单地址 |
| `autoMemory` | 是否自动计算内存 |
| `minMemoryMb` / `maxMemoryMb` | 手动内存上限 |
| `proxyMode` | `system`（默认）/ `none` / `custom` |
| `proxyUrl` / `proxyUsername` / `proxyBypassList` | 自定义代理地址、用户名、例外列表 |
| `authRelayBase` / `authRelayMode` | 认证接口中转基址与模式（`path` / `query`） |
| `bedrockManifestUrl` / `bedrockDirectory` | 基岩版清单地址（留空用核心默认）与安装根目录 |
| `bedrockLipUrl` / `bedrockBLoaderUrl` | 加载器工具地址覆盖项（留空用核心默认） |

```csharp
client.Config;                 // 当前配置
client.SaveConfig();           // 写回
client.ResetConfig();          // 恢复默认
```

---

## CLI

```powershell
Oxygen.Cli list-versions release
Oxygen.Cli install 1.20.1
Oxygen.Cli launch 1.20.1-forge-47.2.0 --ram 0 --xms 0 --json
Oxygen.Cli memory 1.20.1
Oxygen.Cli crash 1.20.1 --log D:\...\latest.log
Oxygen.Cli install-loader neoforge 1.20.1 20.4.237
Oxygen.Cli modrinth search sodium --type mod --loader fabric --game 1.20.1 --limit 5
Oxygen.Cli modrinth info sodium
Oxygen.Cli modrinth versions sodium --loader fabric --game 1.20.1
Oxygen.Cli modrinth install sodium --game 1.20.1
Oxygen.Cli curseforge search jei --game 1.20.1
Oxygen.Cli modpack pack.mrpack --instance D:\instances\pack
Oxygen.Cli java 1.20.1
Oxygen.Cli config show

# 2.0.0 / 2.1.0 新增
Oxygen.Cli instance create "生存服" 1.20.1 --loader fabric
Oxygen.Cli instance set 生存服 jvmargs "-XX:+UseG1GC"
Oxygen.Cli instance launch 生存服
Oxygen.Cli preflight 生存服
Oxygen.Cli java-download 21
Oxygen.Cli bedrock list
Oxygen.Cli bedrock install 1.21.50.07
Oxygen.Cli bedrock import-store "C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.50.0_x64__8wekyb3d8bbwe"
Oxygen.Cli bedrock launch 1.21.50.07
Oxygen.Cli bedrock detect-packages
Oxygen.Cli bedrock manifest-refresh
Oxygen.Cli bedrock import-instance "D:\pkg\Minecraft-1.21.50.msixbundle" "生存服"
Oxygen.Cli bedrock login-device
Oxygen.Cli bedrock deploy-loader 生存服 --loader levi
Oxygen.Cli proxy
```

常用全局选项：`--dir`（.minecraft 目录）、`--java`、`--mirror`、`--threads`、`--parallel`、`--isolate`、`--no-config`、`--proxy`、`--relay`。

---

## 目录结构

```
src/Oxygen/
  OxygenClient.cs        门面：安装/启动/内存/诊断/内容拉取
  LauncherOptions.cs     选项与目录布局（版本隔离）
  OxygenConfig.cs        用户配置读写与恢复默认
  VersionResolver.cs     版本清单与继承链
  MinecraftInstaller.cs  libraries / natives / assets
  Downloader.cs          HTTP 分块并发下载 + sha1
  Launcher.cs            启动计划构建与进程启动
  GameSession.cs         运行会话、实时输出、退出诊断
  MemoryAdvisor.cs       内存自动分配
  Diagnostics/           日志读取、崩溃规则库、诊断结果
  Loaders/               Fabric/Quilt/Forge/NeoForge/OptiFine
  Mods/                  Modrinth / CurseForge / 整合包 / ModPreflight 预校验
  Net/                   代理设置（ProxySettings）、认证端点与中转（AuthEndpoints）
  Instances/             实例模型与管理器
  Java/                  Java 运行时自动下载
  Bedrock/               包识别/自持清单/实例/加载器/账号票据/启动/崩溃解析
src/Oxygen.Cli/          命令行入口
```

---

## 说明

- 本项目提供启动器核心能力：账号登录（微软设备码 / 远程连接 / 离线）与 `LaunchSettings` 外部传入两种方式都支持。
- 下载内容来自 Mojang、Modrinth、CurseForge 等第三方，请遵守其各自的服务条款。
- 与 Mojang / Microsoft 无任何关联。

## 许可证

[MIT](LICENSE.md)