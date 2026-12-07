# Oxygen Launcher Core（不再新增功能，仅修复严重 bug，后续功能开发请见 Rust 重写版（OxygenRustCore））

[English](README.en.md) | 简体中文

Minecraft Java 版 + 基岩版（MCBE）启动器核心库（.NET Framework 4.8）。目标只有一个：**客户端只需要写前端交互页面和少量与 core 的交互**。

安装、启动、内存分配、崩溃诊断、模组/光影/材质/整合包拉取、实例管理、Mod 预校验、Java 自动下载，以及基岩版的下载/登录/启动全部由核心完成，并且所有结果都是结构化对象，可直接 JSON 序列化丢给前端展示。

用户资产保护也由核心承担：文件完整性校验与自动修复、存档与游戏目录备份（含增量备份）、`servers.dat` 服务器列表读写与批量状态查询、多账号管理与切换。

---

## 特性

| 能力 | 说明 |
|---|---|
| 原版安装 | 版本清单解析、继承链合并、libraries/natives/assets 下载，支持 BMCLAPI 镜像与并发分块下载 |
| 账号登录 | 微软设备码 OAuth → XBL → XSTS → Minecraft 换票；远程连接（aka.ms/remoteconnect）回填登录；离线登录；外置登录（LittleSkin 等标准 Yggdrasil）；`refresh_token` 用 DPAPI 加密落盘 |
| 多账号 | 账号列表 + 切换 + 删除，兼容旧版单账号文件；`{ active, accounts[] }` 结构 |
| 加载器 | Fabric / Quilt / Forge / NeoForge / OptiFine 一键安装，自动生成可启动版本 |
| 启动 | 规则（rules）求值、参数模板替换、`${...}` 占位符、日志配置注入、版本隔离 |
| 内存自动分配 | 按物理内存 + Java 32/64 位 + 游戏版本 + 模组数量自动给出 `-Xms/-Xmx` |
| 崩溃诊断 | 日志/崩溃报告正则规则库，输出原因 + 解决方案 + 日志证据 + 置信度 |
| 启动日志 | 运行时实时写 `game-*.log`，并落盘结构化 `launch-*.json`（命令行 / Java / 内存 / 退出码 / 诊断结论），可列举、回放、清理 |
| 内容拉取 | Modrinth 搜索/详情/版本/下载，CurseForge 搜索/下载 |
| 整合包 | `.mrpack`（Modrinth）与 `.zip`（CurseForge）解包安装，自动识别加载器与游戏版本 |
| 配置 | `<mc>/Oxygen/config.json`，Java 选择、版本隔离、下载源、内存上限等 |
| 网络代理 | 系统代理自动读取 / 关闭 / 自定义 HTTP 代理，统一下发给下载器与认证链路 |
| 认证中转 | 微软认证端点可改写为国内中转地址（path 或 query 模式），应对超时 |
| 实例模型 | 每个实例独立目录与配置：Java 路径、JVM 参数、游戏参数、环境变量、内存、预校验策略、完整性校验开关 |
| 实例导出/导入 | 实例整体打包为 zip（配置 / mods / config / saves / resourcepacks），导入绝不覆盖已有实例 |
| Mod 预校验 | 启动前扫描 `mods`，解析 Fabric/Quilt/Forge/NeoForge 元数据，检测缺失前置与 Mod ID 冲突 |
| 模组更新 | 只提示不强制；可按 ModId 查 Modrinth 匹配当前 loader + 游戏版本，自动补全缺失前置到 `mods/`；「不再询问」持久化到配置 |
| 完整性校验 | 按版本清单校验 libraries / assets / 客户端 jar 的 SHA1，缺失或损坏自动重下 |
| 备份 | 存档与整个游戏目录打包备份，支持增量备份、链式恢复、删除；恢复时旧数据一律改名为 `(原名).backup{N}`，绝不覆盖 |
| 服务器列表 | `servers.dat`（NBT）读写，添加/删除/重命名/图标，批量并发 ping 查看多服务器状态 |
| 下载续传 | 失败保留 `.part` / `.partstate`，下次按已下载长度 Range 续传；分块模式跨会话跳过已完成块 |
| Java 自动下载 | 解析 Mojang 官方 runtime 清单，按组件匹配下载并解压到 `runtime/`，安装后校验 |
| 基岩版 MCBE | Appx 包识别（UWP / GDK）、核心自持版本清单（远程 + 本地缓存 + 内置离线清单 + 本机合成）、隔离便携版与独立实例、加载器注入（LeviLamina / BLoader，事务式）、设备码账号票据、双分支启动与崩溃日志解析、RakNet 服务器 ping |

核心**不硬编码任何密钥**：CurseForge API Key 只从配置文件或环境变量 `CURSEFORGE_API_KEY` 读取；微软登录只用公开的 Azure 应用 `client_id`（见下节），不存在任何 client_secret，用户令牌全部在运行时产生。除 `client_id` / 第三方 API Key / 用户 token 外，清单地址与加载器地址全部由核心内置，用户无需填写。

---

## 2.3.1 更新摘要

本次集中在**账号体系**、**用户资产保护**与**实例 / Mod 精细管理**，全部为追加能力，不破坏既有接口。

- **外置登录**：标准 Yggdrasil（`authenticate` / `refresh` / `validate`），适配 LittleSkin 等第三方皮肤站，返回统一 `MinecraftAccount`（`IsExternal = true`）。
- **多账号管理**：`AccountStore` 从单账号升级为账号列表，`GetAccounts / SwitchAccount / RemoveAccount / RestoreAccount`，旧版 `accounts.json` 自动兼容。
- **模组更新只提示**：启动前输出更新报告，不自动替换文件；`modUpdatePrompt` / `skipModUpdatePrompt` 控制是否询问与「不再询问」。
- **缺失前置自动补全**：解析依赖树 → 按 ModId 查 Modrinth 匹配当前 loader + 游戏版本 → 自动下载到 `mods/`，装完重跑预校验。
- **完整性校验与修复**：`integrity check|repair`，逐文件比对 SHA1，缺失/损坏自动重新下载；可在实例设置里独立开启。
- **存档 / 游戏目录备份**：`<gameDir>/Oxygen/backup/world/<版本>/saves.zip` 与 `.../game/<版本>/game.zip`；可选把版本设置（版本 JSON / `instance.json` / 全局配置）一并打包。
- **增量备份**：每份备份记录文件 SHA1 与 `base` 指向上一份，未变化文件不重复压缩；恢复自动按链展开。
- **恢复绝不覆盖**：世界 → `WorldA.backup1`；游戏目录 → `<目录名>.backup1`；备份文件自身 → `saves.backup1.zip`，序号递增。
- **服务器列表**：`servers.dat` 读写（NBT，与游戏内列表完全兼容）+ 批量并发 ping。
- **实例导出 / 导入**：实例整体打包为 zip（`instance.json` / `mods` / `config` / `saves` / `resourcepacks`），导入解压到临时目录校验后再落位，绝不覆盖已有实例。
- **启动日志写入文件**：运行时实时写 `game-*.log`，并额外落盘结构化 `launch-*.json`（完整命令行、Java、内存、退出码、诊断结论），可列举 / 回放 / 清理。
- **Bedrock 服务器 ping**：RakNet UDP 无连接 ping，返回在线人数 / 延迟 / 版本 / MOTD，与 Java 版 TCP ping 并列。
- **下载断点续传**：失败不再删除 `.part`，下次（含下次启动）按已有长度发 Range 续传；分块下载把已完成块记录在 `.partstate`，跨会话继续。
- **缺失前置循环检测**：前置补全改为多轮循环——每轮下载后重新扫描，直到不再发现新缺失；已尝试过的 ModId 不再重试，前置互指也能自动终止。
- **authlib-injector 注入**：外置账号启动时自动下载注入器并注入 `-javaagent`，外置登录开箱可用。
- **实例回收站**：`instance delete` 默认把实例移入 `<mc>/Oxygen/trash/<id>-<时间>`，`instance trash list|restore|empty|purge` 可列出 / 还原 / 清空 / 按天数清理；只有 `--permanent` 才真正永久删除。
- **Mod 启用 / 禁用**：`mod list|enable|disable|enable-all|disable-all`，通过 `.jar` ↔ `.jar.disabled` 改名实现，与预校验、内存建议、游戏加载天然兼容，无需额外状态文件。
- **基岩版多账号**：与 Java 版一致采用 `{ active, accounts[] }` 结构，`bedrock accounts list|switch|remove|clear`，旧版单账号文件首次读取时自动迁移。
- **基岩版服务器列表**：持久化到 `<bedrock>/servers.json`，`bedrock servers list|add|remove|rename|ping`，可直接批量 RakNet ping 已保存服务器。
- **实例重命名**：补全 CLI `instance rename <id> <新名称>`。
- **整合包反向导出**：`instance export-mrpack <id>` 生成标准 `.mrpack`（`modrinth.index.json` + `overrides/`），Modrinth 上查得到的 Mod 只记录下载地址，可直接分享给他人安装。
- **英文 README**：`README.en.md` 与中文内容逐段对应。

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
inst.Config.IntegrityCheck = true;     // 启动前校验 libraries/assets/jar 的 SHA1
inst.Config.IntegrityRepair = true;    // 校验失败自动重下
inst.Config.ModUpdateCheck = true;     // 启动前检查模组更新（只提示）
inst.Config.AutoInstallDependencies = true;  // 缺失前置自动下载到 mods/
inst.Save();

var session = await client.LaunchInstanceAsync(inst.Id, account);
```

实例目录结构：`<instances>/<id>/` 下含 `instance.json`、`mods/`、`config/`、`saves/`、`resourcepacks/` 等。`client.Instances` 提供 `List / Create / Delete / Duplicate / Get`。

`LaunchInstanceAsync` 的启动前顺序（每一步都可独立开关）：完整性校验 → 自动修复 → Mod 预校验 → 缺失前置自动补全 → 模组更新提示（仅提示）。

### 实例导出 / 导入（2.3.1）

导出把整个实例目录打成 zip（跳过运行时 `logs/`），默认落在 `<mc>/Oxygen/exports/<id>-<时间>.zip`，同名文件绝不覆盖。导入先解压到 `.import-*` 临时目录并校验 `instance.json`，确认有效后才整体移入实例目录，因此损坏的包不会留下半成品：

```csharp
var exported = client.ExportInstance("1.20.1-survival");           // 可传第二个参数指定 zip 路径
Console.WriteLine(exported.ToText());

var imported = client.ImportInstance(exported.FilePath);           // 可传第二个参数覆盖显示名
Console.WriteLine(imported.Id + " " + imported.Name);
```

```powershell
Oxygen.Cli instance export 1.20.1-survival
Oxygen.Cli instance export 1.20.1-survival D:\backup\survival.zip
Oxygen.Cli instance import D:\backup\survival.zip 我的整合包
```

### 实例回收站与重命名（2.3.1）

`Delete` 默认**不删数据**，而是把整个实例目录移动到 `<mc>/Oxygen/trash/<id>-<时间戳>`，并在目录内写一份 `trash.json` 记录原 id / 原名称 / 删除时间。只有显式传 `permanent = true`（CLI 的 `--permanent`）才会真正删除：

```csharp
client.Instances.Delete("1.20.1-survival");            // 移入回收站
client.Instances.Delete("1.20.1-survival", true);      // 永久删除

foreach (var e in client.Instances.ListTrash()) Console.WriteLine(e.ToText());

var restored = client.Instances.RestoreFromTrash("1.20.1-survival");  // 回收站目录名 / 原 id / 原名均可
Console.WriteLine(restored.Id + " " + restored.Name);

client.Instances.EmptyTrash();          // 清空
client.Instances.PurgeTrash(30);        // 只清理超过 30 天的条目
```

- 还原时若已有同名实例，自动追加序号生成新 id，绝不覆盖
- 还原后 id 优先沿用原 id，`instance.json` 里的显示名保持不变
- 重命名只改显示名，实例目录 id 不变：`inst.Rename("生存服")`

```powershell
Oxygen.Cli instance rename 1.20.1-survival 生存服
Oxygen.Cli instance delete 1.20.1-survival
Oxygen.Cli instance delete 1.20.1-survival --permanent
Oxygen.Cli instance trash list
Oxygen.Cli instance trash restore 1.20.1-survival
Oxygen.Cli instance trash empty
Oxygen.Cli instance trash purge 30
```

### 导出为标准 .mrpack（2.3.1）

`ExportInstanceAsMrpackAsync` 把实例反向生成 Modrinth 整合包，可直接上传 / 分享，也能被任何支持 `.mrpack` 的启动器安装：

```csharp
var pack = await client.ExportInstanceAsMrpackAsync("1.20.1-survival", @"D:\packs\survival.mrpack");
Console.WriteLine(pack.ToText());
```

生成内容：

- `modrinth.index.json`：`formatVersion` / `game` / `name` / `files[]` / `dependencies`（`minecraft` + `fabric-loader` / `quilt-loader` / `forge` / `neoforge`）
- `mods/*.jar` 先按 SHA1 反查 Modrinth，命中则只记录 `downloads` / `hashes` / `fileSize`（体积小、可复现）
- 未命中的自定义 jar，以及 `config` / `resourcepacks` / `shaderpacks` / `defaultconfigs` 全部打进 `overrides/`
- 目标文件已存在时直接报错，绝不覆盖

回装验证：`Oxygen.Cli modpack <file.mrpack> --instance <目录>` 与导出逻辑双向对齐。

```powershell
Oxygen.Cli instance export-mrpack 1.20.1-survival D:\packs\survival.mrpack
Oxygen.Cli instance export-mrpack 1.20.1-survival --summary "轻量生存整合"
```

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

## Mod 启用 / 禁用（2.3.1）

启停完全基于文件名后缀 `.jar` ↔ `.jar.disabled`，不写任何状态文件，因此与游戏加载、Mod 预校验、内存建议天然一致：被禁用的 Mod 游戏不会加载，预校验也不会再报告它的缺失前置。

```csharp
var mods = client.ListMods("1.20.1-survival");        // ModFileInfo：FileName / Enabled / Size
client.SetModEnabled("1.20.1-survival", "sodium.jar", false);   // → sodium.jar.disabled
client.SetModEnabled("1.20.1-survival", "sodium.jar.disabled", true);

client.SetInstanceModEnabled("1.20.1-survival", false);   // 全部禁用
client.SetInstanceModEnabled("1.20.1-survival", true);    // 全部启用
```

- 传入已禁用的文件名（`xxx.jar.disabled`）同样能命中，不需要调用方自己拼后缀
- 目标文件不存在时返回 `false`，不会静默创建文件
- 目录参数既可以是实例 id，也可以是直接的 `mods` 目录

```powershell
Oxygen.Cli mod list 1.20.1-survival
Oxygen.Cli mod disable 1.20.1-survival sodium.jar
Oxygen.Cli mod enable 1.20.1-survival sodium.jar
Oxygen.Cli mod disable-all 1.20.1-survival
Oxygen.Cli mod enable-all 1.20.1-survival
```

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

### 基岩版多账号（2.3.1）

账号存储从单账号升级为与 Java 版一致的 `{ active, accounts[] }` 结构，文件为 `<bedrock>/auth/accounts.json`；旧版单账号 `account.json` 首次读取时自动迁移为新结构并清理旧文件：

```csharp
foreach (var acc in client.Bedrock.Accounts.LoadAllAccounts())
    Console.WriteLine(acc.ToText());

client.Bedrock.Accounts.SwitchAccount("Steve");   // Gamertag 或 XUID
client.Bedrock.Accounts.RemoveAccount("Alex");    // 删除当前账号时自动切到下一个
client.Bedrock.Accounts.LogoutAll();              // 清除全部账号与票据
```

- 每个账号的 `refresh_token` 独立用 DPAPI（CurrentUser）加密落盘，文件标记为隐藏
- 票据缓存按 XUID 分文件保存（`ticket-<xuid>.json`），切换账号不会串票
- `SaveAccount` 按 XUID / Gamertag upsert，重复登录同一账号不会产生重复条目

```powershell
Oxygen.Cli bedrock accounts list
Oxygen.Cli bedrock accounts switch Steve
Oxygen.Cli bedrock accounts remove Alex
Oxygen.Cli bedrock accounts clear
```

### 服务器状态 ping（2.3.1）

基岩版使用 RakNet UDP 协议（Unconnected Ping / Pong），与 Java 版 TCP ping 完全不同，核心内置了独立实现：

```csharp
var one = await client.PingBedrockServerAsync("play.example.com", 19132, timeoutMs: 3000);
Console.WriteLine(one.ToText());     // 在线 / 版本 / 人数 / MOTD / 延迟

var many = await client.PingBedrockServersAsync(new[] { "a.example.com", "b.example.com:19132" });
foreach (var s in many) Console.WriteLine(s.ToText());
```

- 地址支持 `主机`、`主机:端口`、`[IPv6]:端口`，缺省端口 19132
- 返回 `Online`、`Version`、`Players/MaxPlayers`、`Motd`（`MotdLine1` / `MotdLine2`）、`LatencyMs`
- 离线服务器返回 `Online = false` 并带失败原因，不会抛异常；批量查询内部并发，顺序与输入一致

```powershell
Oxygen.Cli bedrock ping play.example.com 1.2.3.4:19132
```

### 基岩版服务器列表（2.3.1）

与 Java 版 `servers.dat` 管理对齐，基岩版用独立 JSON 持久化到 `<bedrock>/servers.json`，并与上面的 RakNet ping 直接对接：

```csharp
var servers = client.Bedrock.Servers;                     // BedrockServerList
servers.Add("生存服", "play.example.com:19132", "主城");
servers.Rename("生存服", "主城服");
servers.Remove("play.example.com:19132");                 // 名称或地址均可
servers.Save();

var results = await client.Bedrock.PingSavedServersAsync(3000);
foreach (var r in results) Console.WriteLine(r.ToText());  // 名称 + 在线/人数/延迟/版本
```

- 条目包含 `Name` / `Address` / `Notes` / `Hidden`，`DisplayName` 在名称留空时回退到地址
- 地址可省略端口，缺省 19132；支持 `[IPv6]:port`
- 批量 ping 并发执行且顺序与列表一致，离线服务器不会中断整批查询

```powershell
Oxygen.Cli bedrock servers list
Oxygen.Cli bedrock servers add play.example.com:19132 生存服
Oxygen.Cli bedrock servers rename 生存服 主城服
Oxygen.Cli bedrock servers remove 主城服
Oxygen.Cli bedrock servers ping
```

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

### 外置登录（LittleSkin 等 Yggdrasil）

标准 Yggdrasil 协议（`authenticate` / `refresh` / `validate`），适配 LittleSkin、Blessing Skin 等第三方皮肤站。基址既可在配置里固定，也可每次传入：

```csharp
var account = await client.LoginExternalAsync(
    username: "Steve",
    password: "••••••",
    baseUrl: "https://littleskin.cn/api/yggdrasil");   // 缺省读 config 的 externalAuthBase

// account.IsExternal == true，AccessToken / ClientToken / Uuid 已填充
// 之后再登录同一站点会优先走 refresh，失败才重新 authenticate
```

命令行：

```powershell
Oxygen.Cli config set externalAuthBase https://littleskin.cn/api/yggdrasil
Oxygen.Cli login --external Steve --password "••••••"
Oxygen.Cli login --external Steve            # 密码读环境变量 OXYGEN_EXTERNAL_PASSWORD
```

外置账号与微软 / 离线账号统一为 `MinecraftAccount`，`ApplyTo(settings, versionId)` 同样可用，启动链路无需区分来源。

**authlib-injector 自动注入**：外置账号启动时核心会自动下载 `authlib-injector.jar`（缓存在 `<mc>/Oxygen/authlib-injector/`），并在 `BuildPlan` 的 JVM 参数中追加 `-javaagent:<jar>=<认证基址>`，同时预取认证服务器元数据（`-Dauthlibinjector.yggdrasil.prefetched`）。不需要用户手动下载或手写 JVM 参数：

```csharp
await client.EnsureAuthlibInjectorAsync();     // 手动预装/更新（force: true 强制刷新）
await client.LaunchGameAsync(settings);        // 外置账号启动时自动注入
```

```powershell
Oxygen.Cli authlib                 # 下载/更新注入器并打印将注入的参数
Oxygen.Cli authlib --force         # 强制刷新到最新版
Oxygen.Cli config set authlibInjectorUrl https://example.com/latest.json   # 自定义元数据地址
```


### 多账号管理与切换

账号文件结构为 `{ active, accounts[] }`，旧版单账号文件会在首次读取时自动迁移。

```csharp
foreach (var acc in client.GetAccounts())          // 全部已保存账号
    Console.WriteLine(acc.Name + "  " + acc.Uuid);

var current = client.SwitchAccount("Steve");        // 按名字或 UUID 切换，返回当前账号
client.RemoveAccount("Steve");                      // 删除指定账号（当前账号被删会自动切到下一个）
var restored = client.RestoreAccount();             // 恢复上次使用的账号
```

命令行：

```powershell
Oxygen.Cli accounts list
Oxygen.Cli accounts switch Steve
Oxygen.Cli accounts remove Steve
```

### 存取与安全

- 账号文件 `<mc>/Oxygen/accounts.json`，Windows 下标记为隐藏文件
- 多账号全部存在同一文件内，`refresh_token` 逐个用 **DPAPI（CurrentUser）** 加密；不可用时降级为明文（文件仍隐藏）
- `client.Logout()` 删除账号文件并清空 `CurrentAccount`
- `client.CurrentAccount` / `client.AccountChanged` 供 UI 绑定
- 未配置 `authClientId` 时，登录接口会抛出明确的错误提示，而不是静默失败

命令行验收：

```powershell
Oxygen.Cli login                    # 设备码流程
Oxygen.Cli login --remote           # 远程连接流程 (aka.ms/remoteconnect)
Oxygen.Cli login --offline Steve    # 离线
Oxygen.Cli login --external Steve --password xxx   # 外置登录（LittleSkin 等）
Oxygen.Cli login --silent           # 静默续期
Oxygen.Cli whoami [--json]
Oxygen.Cli accounts list            # 多账号
Oxygen.Cli logout
Oxygen.Cli launch 1.20.1 --account  # 用已保存账号启动
```

---

## 下载与断点续传（2.3.1）

[Downloader.cs](file:///d:/新建文件夹/net48launchercore/src/Oxygen/Downloader.cs) 的所有下载（版本、libraries、assets、模组、整合包、Java、基岩安装包）共用同一套续传逻辑：

- 下载先写 `<目标>.part`，成功后校验 SHA1 再改名为正式文件；
- 中断（断网、关闭程序、取消）时**保留 `.part`**，下次下载发现已存在部分内容时按 `Range: bytes=<已有长度>-` 追加，而不是从头再来；
- 分块并发模式把「已完成的块」记录在 `<目标>.partstate`，跨会话继续时跳过这些块，只补剩余块；
- 仅当最终校验失败（内容确实损坏）才清空 `.part` 与 `.partstate` 重新开始；
- 服务器不支持 Range（返回 200 而非 206）时自动退化为整体重下，逻辑不会卡住。

因此大文件（资源包、整合包、Java 运行时）在网络抖动或程序重启后都能接着下，不需要手动删临时文件。

---

## 完整性校验与修复（2.3.1）

安装时校验之外，运行中文件损坏也有手段：按版本清单逐文件比对 SHA1，缺失或哈希不符的一律重新下载。

```csharp
var report = await client.CheckIntegrityAsync("1.20.1", progress);   // 只检查
if (!report.Ok)
{
    Console.WriteLine(report.ToText());                              // 列出缺失 / 损坏的文件
    report = await client.RepairIntegrityAsync("1.20.1", progress);  // 自动重下
}
```

覆盖范围：`libraries/`、`assets/`（含索引与对象）、客户端 jar。可在实例设置里独立开关，启动前自动执行：

```csharp
inst.Config.IntegrityCheck = true;   // 启动前校验
inst.Config.IntegrityRepair = true;  // 校验失败时自动修复
```

命令行：

```powershell
Oxygen.Cli integrity check 1.20.1
Oxygen.Cli integrity repair 1.20.1
Oxygen.Cli instance set 生存服 integrity true
Oxygen.Cli instance set 生存服 integrity-repair true
```

---

## 备份与恢复（2.3.1）

### 目录约定

```
<gameDir>/Oxygen/backup/
  world/<版本>/saves.zip        # 存档备份
  world/<版本>/saves.backup1.zip
  game/<版本>/game.zip          # 整个游戏目录备份
  game/<版本>/game.backup1.zip
```

每份备份内附带 `oxygen-backup.json` 清单：备份类型、版本、时间、包含的世界/目录名、是否含版本设置，以及**每个文件的 SHA1** 与 `base`（上一份备份）。

### 备份

```csharp
var world = client.BackupWorlds(gameDir, "1.20.1");                    // 全部世界
var one   = client.BackupWorlds(gameDir, "1.20.1", new[] { "WorldA" }); // 指定世界
var game  = client.BackupGame(gameDir, "1.20.1", includeVersionSettings: true);
Console.WriteLine(game.ToText());   // 已备份游戏: 1.20.1 → ...（增量备份，基于 game.backup1.zip，跳过 N 个未变化文件）
```

`includeVersionSettings` 为 `true` 时，额外把版本 JSON、`instance.json` 与全局配置一并打包，恢复时一并还原。

### 增量

再次备份时与上一份（整条链）比对文件哈希，**未变化的文件不重复压缩**，只写入新增/修改的文件，并记录 `base` 指向上一份。恢复时自动按链展开，先应用基准备份再覆盖当前备份，结果与全量备份完全一致。

### 恢复：绝不覆盖

| 对象 | 已有同名内容时 |
|---|---|
| 世界 | 先把 `WorldA` 改名为 `WorldA.backup1`，再把备份解压回 `WorldA` |
| 游戏目录 | 先把 `<目录>` 改名为 `<目录>.backup1`，再解压回原路径 |
| 备份文件 | 旧的 `saves.zip` 改名为 `saves.backup1.zip`，新备份用原名 |
| 版本设置 | 目标文件已存在时改名为 `xxx.backupN.json` |

序号自动递增（`backup1` → `backup2` → …），从不原地替换。若原目录被游戏进程占用导致无法改名，则退化为解压到 `.backupN` 目录，仍然不破坏现有数据。

```csharp
var result = client.RestoreWorldBackup(zipPath, gameDir);
Console.WriteLine(result.ToText());   // 已恢复世界备份: WorldA → ...\saves
var gameResult = client.RestoreGameBackup(gameZipPath, gameDir);
Console.WriteLine(gameResult.ToText()); // 已恢复游戏备份: 1.20.1 → ...
```

### 列表与删除

```csharp
foreach (var b in client.ListBackups(gameDir)) Console.WriteLine(b.ToText());

string reason;
client.DeleteBackup(zipPath, out reason);   // 若该备份是其它增量备份的 base，会拒绝删除并给出原因
```

命令行：

```powershell
Oxygen.Cli backup world 1.20.1
Oxygen.Cli backup world 1.20.1 --world WorldA
Oxygen.Cli backup game 1.20.1 --settings
Oxygen.Cli backup list --version 1.20.1
Oxygen.Cli backup restore "<...>\saves.zip" --version 1.20.1
Oxygen.Cli backup delete "<...>\saves.zip"
```

---

## 服务器列表（2.3.1）

直接读写游戏的 `servers.dat`（NBT 格式，与游戏内列表完全兼容），无需进游戏手动添加。

```csharp
var list = client.LoadServers(gameDir);
list.Add("生存服", "mc.example.com:25565", acceptTextures: true);
list.Rename("生存服", "新名字");
list.Remove("mc.example.com");
list.SetIcon("生存服", "data:image/png;base64,...");
list.Save();
Console.WriteLine(list.ToText());
```

批量查状态（并发，一次拿到全部服务器的 MOTD / 在线人数 / 延迟 / 图标）：

```csharp
var statuses = await client.PingServerListAsync(gameDir);          // 直接查 servers.dat 里全部服务器
var custom   = await client.PingServersAsync(new[] { "a.com", "b.com:25566" });
foreach (var s in statuses) Console.WriteLine(s.ToText());          // 在线 / 离线 / 人数 / 延迟
```

命令行：

```powershell
Oxygen.Cli server list --version 1.20.1
Oxygen.Cli server add 生存服 mc.example.com:25565 --version 1.20.1
Oxygen.Cli server rename 生存服 新名字 --version 1.20.1
Oxygen.Cli server remove 生存服 --version 1.20.1
Oxygen.Cli server ping --version 1.20.1
```

---

## 模组更新与前置补全（2.3.1）

### 只提示，不强制

启动前扫描 `mods`，按 ModId 查 Modrinth 匹配当前加载器与游戏版本，输出「有更新」报告，**不会自动替换任何文件**。

```csharp
var report = await client.CheckModUpdatesAsync(modsDir, "fabric", "1.20.1", progress);
Console.WriteLine(report.ToText());
```

是否提示由配置控制，「不再询问」会持久化：

```csharp
client.SetModUpdatePrompt(enabled: true, skip: false);   // 每次启动前询问
client.SetModUpdatePrompt(enabled: false, skip: true);   // 不再询问
```

配置项：`modUpdatePrompt`（`true` / `false` / 留空=默认提示）、`skipModUpdatePrompt`（`true` = 不再询问）。

### 缺失前置自动补全

预校验发现缺失前置时，按 ModId 查 Modrinth 中**适配当前加载器与游戏版本**的版本，自动下载到 `mods/`，装完重跑预校验。

**循环检测（2.3.1）**：新下载的前置自身可能还缺前置，因此补全改为多轮循环——每轮结束后重新扫描 `mods` 目录，把新出现的缺失并入下一轮；已尝试过的 ModId 不会重复下载，最多 6 轮自动终止（前置互指、循环依赖不会死循环）。返回结果里包含每一轮的下载记录与最终残留缺失：

```csharp
inst.Config.AutoInstallDependencies = true;   // 实例级开关
var result = await client.InstallMissingModDependenciesAsync(modsDir, "fabric", "1.20.1", progress);
Console.WriteLine(result.ToText());           // 含轮次与最终仍未补全的清单
```

命令行：

```powershell
Oxygen.Cli mod-update check 1.20.1 --loader fabric
Oxygen.Cli mod-update install-deps 1.20.1 --loader fabric
Oxygen.Cli mod-update check --instance 生存服
Oxygen.Cli instance set 生存服 auto-deps true
Oxygen.Cli config set skipModUpdatePrompt true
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

### 启动日志落盘（2.3.1）

每次启动都会在 `<gameDir>/Oxygen/logs/` 下写两份文件：

- `game-<时间>.log`：运行时实时追加的完整输出（原有能力）
- `launch-<时间>.json`：结构化启动记录，启动时先落盘基础信息（版本、账号、Java、内存、JVM 参数），进程退出后补全退出码与诊断结论（崩溃标题 / 解决方案）

```csharp
foreach (var r in client.ListLaunchLogs(gameDir, max: 20))
    Console.WriteLine(r.StartedAt + " " + r.VersionId + " 退出码 " + r.ExitCode + " " + r.DiagnosisTitle);

var record = client.ReadLaunchLog(path);       // 反序列化单条记录
client.PruneLaunchLogs(gameDir, keep: 50);     // 只保留最近 50 条，退出时自动执行
```

```powershell
Oxygen.Cli launch-log list 10
Oxygen.Cli launch-log show <json路径>
Oxygen.Cli launch-log prune 50
```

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
| `externalAuthBase` | 外置登录（Yggdrasil）基址，如 `https://littleskin.cn/api/yggdrasil` |
| `modUpdatePrompt` | 启动前是否提示模组更新（留空 = 提示） |
| `skipModUpdatePrompt` | `true` = 不再询问模组更新 |
| `autoInstallModDependencies` | 是否自动补全缺失前置（实例级 `autoInstallDependencies` 可覆盖） |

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

# 2.3.1 新增
Oxygen.Cli login --external Steve --password xxx --auth-base https://littleskin.cn/api/yggdrasil
Oxygen.Cli accounts list
Oxygen.Cli accounts switch Steve
Oxygen.Cli accounts remove Steve
Oxygen.Cli integrity check 1.20.1
Oxygen.Cli integrity repair 1.20.1
Oxygen.Cli backup world 1.20.1 --world WorldA
Oxygen.Cli backup game 1.20.1 --settings
Oxygen.Cli backup list --version 1.20.1
Oxygen.Cli backup restore "<...>\Oxygen\backup\world\1.20.1\saves.zip" --version 1.20.1
Oxygen.Cli backup delete "<...>\saves.zip"
Oxygen.Cli server add 生存服 mc.example.com:25565 --version 1.20.1
Oxygen.Cli server ping --version 1.20.1
Oxygen.Cli mod-update check 1.20.1 --loader fabric
Oxygen.Cli mod-update install-deps 1.20.1 --loader fabric
Oxygen.Cli config set skipModUpdatePrompt true
# 2.3.1 追加
Oxygen.Cli instance export 1.20.1-survival
Oxygen.Cli instance import D:\backup\survival.zip 我的整合包
Oxygen.Cli launch-log list 10
Oxygen.Cli launch-log show "<...>\Oxygen\logs\launch-....json"
Oxygen.Cli launch-log prune 50
Oxygen.Cli bedrock ping play.example.com 1.2.3.4:19132
Oxygen.Cli authlib
Oxygen.Cli config set authlibInjectorUrl https://example.com/latest.json
# 2.3.1 追加（回收站 / Mod 启停 / 基岩多账号与服务器列表 / mrpack 导出）
Oxygen.Cli instance rename 1.20.1-survival 生存服
Oxygen.Cli instance delete 1.20.1-survival
Oxygen.Cli instance trash list
Oxygen.Cli instance trash restore 1.20.1-survival
Oxygen.Cli instance trash purge 30
Oxygen.Cli instance export-mrpack 1.20.1-survival D:\packs\survival.mrpack
Oxygen.Cli mod list 生存服
Oxygen.Cli mod disable 生存服 sodium.jar
Oxygen.Cli mod disable-all 生存服
Oxygen.Cli bedrock accounts list
Oxygen.Cli bedrock accounts switch Steve
Oxygen.Cli bedrock servers add play.example.com:19132 生存服
Oxygen.Cli bedrock servers ping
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
  Downloader.cs          HTTP 分块并发下载 + sha1 + 断点续传（.part / .partstate）
  Launcher.cs            启动计划构建与进程启动（含 authlib-injector 注入）
  GameSession.cs         运行会话、实时输出、退出诊断、启动记录落盘
  MemoryAdvisor.cs       内存自动分配
  Diagnostics/           日志读取、崩溃规则库、诊断结果、launch-*.json 启动记录
  Loaders/               Fabric/Quilt/Forge/NeoForge/OptiFine
  Mods/                  Modrinth / CurseForge / 整合包 / ModPreflight 预校验 / ModToggle 启停 / ModpackExporter
  Net/                   代理设置（ProxySettings）、认证端点与中转（AuthEndpoints）
  Instances/             实例模型、管理器、导出/导入、回收站
  Java/                  Java 运行时自动下载
  Authentication/        微软 / 远程连接 / 离线 / 外置登录、多账号存储、authlib-injector
  Integrity/             libraries / assets / 客户端 jar 的 SHA1 校验与修复
  Backup/                存档与游戏目录备份（增量、链式恢复、绝不覆盖）
  Servers/               servers.dat（NBT）读写与服务器批量 ping
  Bedrock/               包识别/自持清单/实例/加载器/多账号票据/服务器列表/启动/崩溃解析/RakNet ping
src/Oxygen.Cli/          命令行入口
```

---

## 目录结构（运行时）

| 路径 | 内容 |
|---|---|
| `<mc>/Oxygen/instances/<id>/` | 实例目录（`instance.json` / `mods` / `config` / `saves`） |
| `<mc>/Oxygen/exports/` | 实例导出 zip 与 `.mrpack` 输出 |
| `<mc>/Oxygen/trash/<id>-<时间>/` | 回收站条目（含 `trash.json` 标记） |
| `<mc>/Oxygen/backup/` | 存档 / 游戏目录备份 |
| `<mc>/Oxygen/logs/` | `game-*.log` 与 `launch-*.json` |
| `<mc>/Oxygen/reports/` | 崩溃诊断报告 |
| `<bedrock>/auth/accounts.json` | 基岩版多账号（`{ active, accounts[] }`） |
| `<bedrock>/auth/ticket-<xuid>.json` | 按账号隔离的票据缓存 |
| `<bedrock>/servers.json` | 基岩版服务器列表 |

---

## 说明

- 本项目提供启动器核心能力：账号登录（微软设备码 / 远程连接 / 离线）与 `LaunchSettings` 外部传入两种方式都支持。
- 下载内容来自 Mojang、Modrinth、CurseForge 等第三方，请遵守其各自的服务条款。
- 与 Mojang / Microsoft 无任何关联。

## 许可证

[MIT](LICENSE.md)
