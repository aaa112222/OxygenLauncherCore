using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Oxygen.Authentication;
using Oxygen.Backup;
using Oxygen.Bedrock;
using Oxygen.Integrity;
using Oxygen.Loaders;
using Oxygen.Mods;
using Oxygen.Servers;

namespace Oxygen
{
    /// <summary>Oxygen 启动器核心门面：整合安装、加载器、模组下载与启动。</summary>
    public class OxygenClient
    {
        public LauncherOptions Options { get; }
        public Downloader Downloader { get; }
        public VersionResolver Versions { get; }
        public MinecraftInstaller Installer { get; }
        public Launcher Launcher { get; }
        public LoaderInstaller Loaders { get; }
        public ModrinthClient Modrinth { get; }
        public CurseForgeClient CurseForge { get; }
        public ModpackInstaller Modpacks { get; }

        /// <summary>实例管理（每个实例独立的 Java、JVM 参数、环境变量）。</summary>
        public InstanceManager Instances { get; }

        /// <summary>Java 自动下载（官方 runtime 清单）。</summary>
        public JavaInstaller Java { get; }

        /// <summary>基岩版（MCBE）下载 / 认证 / 启动独立模块。</summary>
        public Bedrock.BedrockClient Bedrock { get; }

        /// <summary>存档 / 游戏目录备份管理。</summary>
        public BackupManager Backups { get; }

        /// <summary>文件完整性校验与修复（libraries / assets / 客户端 jar）。</summary>
        public IntegrityChecker Integrity { get; }

        /// <summary>模组更新检查与缺失前置自动补全。</summary>
        public ModUpdateService ModUpdates { get; }

        public OxygenClient(LauncherOptions options = null)
        {
            Options = options ?? new LauncherOptions();

            // 读取 <mc>/Oxygen/config.json（Java 选择、版本隔离、下载源、代理等用户偏好）。
            // 显式传入的选项优先：只有未显式指定的项才会被配置覆盖。
            if (Options.UseConfigFile)
            {
                try { Config = OxygenConfig.Load(Options.MinecraftDirectory); Config.ApplyTo(Options); }
                catch { /* 配置文件损坏或无权限时按默认值运行 */ }
            }

            Downloader = new Downloader(Options.Mirror, 3, Options.Proxy)
            {
                MaxConnectionsPerFile = Math.Max(1, Options.MaxDownloadThreads),
                MaxParallelFiles = Math.Max(1, Options.MaxParallelDownloads)
            };
            AuthHttp.Configure(Options.Proxy);
            Versions = new VersionResolver(Options, Downloader);
            Installer = new MinecraftInstaller(Options, Downloader);
            Launcher = new Launcher(Options);
            Loaders = new LoaderInstaller(Options, Downloader);
            Modrinth = new ModrinthClient(Options, Downloader);
            CurseForge = new CurseForgeClient(Options, Downloader);
            Modpacks = new ModpackInstaller(Options, Downloader);
            Accounts = new AccountStore(Options.MinecraftDirectory);
            Instances = new InstanceManager(Options);
            Java = new JavaInstaller(Options, Downloader);
            Bedrock = new Bedrock.BedrockClient(Options, Downloader);
            Backups = new BackupManager(Options);
            Integrity = new IntegrityChecker(Options, Downloader);
            ModUpdates = new ModUpdateService(Modrinth, Downloader);
        }

        /// <summary>当前生效的认证端点（含可选中转）。</summary>
        public AuthEndpoints Endpoints
        {
            get
            {
                if (Options.AuthEndpoints != null) return Options.AuthEndpoints;
                if (Config != null) return Config.BuildAuthEndpoints();
                return AuthEndpoints.Default();
            }
        }

        /// <summary>账号持久化存储（&lt;mc&gt;/Oxygen/accounts.json）。</summary>
        public AccountStore Accounts { get; }

        /// <summary>当前登录账号；未登录时为 null。</summary>
        public MinecraftAccount CurrentAccount { get; private set; }

        /// <summary>登录状态变化（登录/切换/登出）时触发；登出时参数为 null。</summary>
        public event EventHandler<MinecraftAccount> AccountChanged;

        /// <summary>当前生效的用户配置（&lt;mc&gt;/Oxygen/config.json）；未加载时为 null。</summary>
        public OxygenConfig Config { get; private set; }

        /// <summary>把当前配置写回 &lt;mc&gt;/Oxygen/config.json。</summary>
        public void SaveConfig()
        {
            var cfg = Config ?? OxygenConfig.FromOptions(Options);
            cfg.Save(Options.MinecraftDirectory);
            Config = cfg;
        }

        /// <summary>恢复默认配置（写盘并重新应用到选项），返回新配置。</summary>
        public OxygenConfig ResetConfig()
        {
            var cfg = OxygenConfig.Reset(Options.MinecraftDirectory);
            Config = cfg;
            cfg.ApplyTo(Options);
            return cfg;
        }

        /// <summary>
        /// 第一步：申请微软设备码登录。前端把返回的 UserCode 与 VerificationUri 展示给用户，
        /// 然后调用 CompleteMicrosoftLoginAsync 等待授权完成。
        /// </summary>
        public async Task<DeviceCodeChallenge> StartMicrosoftLoginAsync(CancellationToken ct = default(CancellationToken))
        {
            var auth = new MicrosoftAuth(ResolveClientId(), Endpoints);
            return await auth.StartDeviceCodeAsync(ct).ConfigureAwait(false);
        }

        /// <summary>第二步：等待用户在浏览器完成授权，成功后换票、落盘并设为当前账号。</summary>
        public async Task<MinecraftAccount> CompleteMicrosoftLoginAsync(DeviceCodeChallenge challenge,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            if (challenge == null) throw new ArgumentNullException(nameof(challenge));

            var auth = new MicrosoftAuth(ResolveClientId(), Endpoints);
            var ms = await auth.WaitForTokenAsync(challenge, progress, ct).ConfigureAwait(false);
            var account = await XboxAuth.LoginAsync(ms.AccessToken, Endpoints, ct).ConfigureAwait(false);
            account.RefreshToken = ms.RefreshToken;
            Adopt(account);
            return account;
        }

        /// <summary>一步完成设备码登录（申请 + 轮询等待），progress 会收到给用户看的提示文案。</summary>
        public async Task<MinecraftAccount> LoginAsync(IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var challenge = await StartMicrosoftLoginAsync(ct).ConfigureAwait(false);
            progress?.Report(challenge.ToText());
            return await CompleteMicrosoftLoginAsync(challenge, progress, ct).ConfigureAwait(false);
        }

        /// <summary>用已保存的 refresh_token 静默登录；失败（过期/撤销）时抛出 AuthException，需重新走设备码。</summary>
        public async Task<MinecraftAccount> LoginSilentAsync(CancellationToken ct = default(CancellationToken))
        {
            var saved = Accounts.Load();
            if (saved == null)
                throw new AuthException("no_account", "没有已保存的账号，请先登录");
            if (saved.IsOffline)
            {
                Adopt(saved);
                return saved;
            }
            if (string.IsNullOrEmpty(saved.RefreshToken))
                throw new AuthException("no_refresh_token", "已保存账号缺少 refresh_token，请重新登录");

            var auth = new MicrosoftAuth(ResolveClientId(), Endpoints);
            var ms = await auth.RefreshAsync(saved.RefreshToken, ct).ConfigureAwait(false);
            var account = await XboxAuth.LoginAsync(ms.AccessToken, Endpoints, ct).ConfigureAwait(false);
            account.RefreshToken = ms.RefreshToken ?? saved.RefreshToken;
            Adopt(account);
            return account;
        }

        /// <summary>
        /// 第二种登录方式（远程连接 / aka.ms/remoteconnect）：生成授权地址并拉起浏览器。
        /// 用户登录完成后，把浏览器地址栏内容交给 CompleteRemoteConnectLoginAsync 即可。
        /// </summary>
        public RemoteConnectSession StartRemoteConnectLogin(bool openBrowser = true)
        {
            return RemoteConnectLogin.Start(ResolveClientId(), openBrowser, Endpoints);
        }

        /// <summary>第二步：把用户回填的回调地址（或授权码）换成账号，成功后落盘并设为当前账号。</summary>
        public async Task<MinecraftAccount> CompleteRemoteConnectLoginAsync(string codeOrUrl,
            CancellationToken ct = default(CancellationToken))
        {
            var account = await RemoteConnectLogin.SignInAsync(ResolveClientId(), codeOrUrl, ct, Endpoints).ConfigureAwait(false);
            Adopt(account);
            return account;
        }

        /// <summary>离线登录：不联网，UUID 由玩家名派生。</summary>
        public MinecraftAccount LoginOffline(string playerName)
        {
            var account = OfflineAccount.Create(playerName);
            Adopt(account);
            return account;
        }

        /// <summary>
        /// 外置登录（LittleSkin / Blessing Skin 等第三方 Yggdrasil）。
        /// baseUrl 为空时取配置里的 externalAuthBase；登录成功后同样落盘并设为当前账号。
        /// </summary>
        public async Task<MinecraftAccount> LoginExternalAsync(string username, string password,
            string baseUrl = null, CancellationToken ct = default(CancellationToken))
        {
            var url = ExternalAuth.NormalizeBase(baseUrl);
            if (url == null && Config != null) url = ExternalAuth.NormalizeBase(Config.ExternalAuthBase);
            if (url == null) throw new AuthException("no_endpoint", "未配置外置登录地址（config.json 的 externalAuthBase）");

            var account = await ExternalAuth.LoginAsync(url, username, password, null, ct).ConfigureAwait(false);
            Adopt(account);
            return account;
        }

        /// <summary>已保存的全部账号（用于账号列表 / 切换 / 多开）。</summary>
        public List<MinecraftAccount> GetAccounts()
        {
            return Accounts.LoadAll();
        }

        /// <summary>切换当前账号（名字或 UUID），并触发 AccountChanged。</summary>
        public MinecraftAccount SwitchAccount(string nameOrUuid)
        {
            if (!Accounts.SetActive(nameOrUuid)) return null;
            var account = Accounts.Load();
            CurrentAccount = account;
            var handler = AccountChanged;
            if (handler != null) handler(this, account);
            return account;
        }

        /// <summary>删除某个已保存账号（名字或 UUID）；删除当前账号时自动切换到下一个。</summary>
        public bool RemoveAccount(string nameOrUuid)
        {
            if (!Accounts.Remove(nameOrUuid)) return false;
            var account = Accounts.Load();
            CurrentAccount = account;
            var handler = AccountChanged;
            if (handler != null) handler(this, account);
            return true;
        }

        /// <summary>重新读取当前账号（例如启动器重启后恢复登录态）。</summary>
        public MinecraftAccount RestoreAccount()
        {
            var account = Accounts.Load();
            if (account == null) return null;
            CurrentAccount = account;
            var handler = AccountChanged;
            if (handler != null) handler(this, account);
            return account;
        }

        /// <summary>登出当前账号并从保存列表中移除（含 refresh_token）。</summary>
        public void Logout()
        {
            if (CurrentAccount != null && !string.IsNullOrEmpty(CurrentAccount.Name))
            {
                Accounts.Remove(CurrentAccount.Name);
                CurrentAccount = Accounts.Load();
            }
            else
            {
                Accounts.Clear();
                CurrentAccount = null;
            }
            var handler = AccountChanged;
            if (handler != null) handler(this, CurrentAccount);
        }

        private void Adopt(MinecraftAccount account)
        {
            CurrentAccount = account;
            Accounts.Save(account);
            var handler = AccountChanged;
            if (handler != null) handler(this, account);
        }

        private string ResolveClientId()
        {
            if (!string.IsNullOrWhiteSpace(Options.AuthClientId)) return Options.AuthClientId;
            if (Config != null && !string.IsNullOrWhiteSpace(Config.AuthClientId)) return Config.AuthClientId;
            return null;
        }

        /// <summary>按机器、版本与模组数量给出内存建议（供前端展示/调节）。</summary>
        public MemoryRecommendation RecommendMemory(string versionId, string javaExecutable = null)
        {
            var java = javaExecutable;
            if (string.IsNullOrEmpty(java))
            {
                try { java = JavaResolver.Select(Options, null, versionId).Executable; }
                catch { java = null; }
            }
            return MemoryAdvisor.Recommend(Options, versionId, java);
        }

        /// <summary>分析上一次运行留下的日志/崩溃报告（无需重新启动游戏）。</summary>
        public DiagnosisResult AnalyzeLastCrash(string versionId)
        {
            var gameDir = Options.GameDir(versionId);
            var lines = new List<string>();
            lines.AddRange(GameLogs.ReadLatestLog(gameDir));
            lines.AddRange(GameLogs.ReadAllCrashReports(gameDir));

            int required = 0, actual = 0;
            try
            {
                var sel = JavaResolver.Select(Options, null, versionId);
                required = sel.RequiredMajor;
                actual = sel.Runtime != null ? sel.Runtime.MajorVersion : 0;
            }
            catch { }

            var ctx = new CrashContext
            {
                VersionId = versionId,
                GameDir = gameDir,
                LogPath = GameLogs.LatestLogPath(gameDir),
                RequiredJava = required,
                ActualJava = actual,
                ModFiles = new List<string>()
            };
            return CrashAnalyzer.Analyze(lines, ctx);
        }

        /// <summary>为上一次崩溃导出诊断报告，返回报告文件路径。</summary>
        public string ExportLastCrashReport(string versionId)
        {
            var diag = AnalyzeLastCrash(versionId);
            var ctx = new CrashContext
            {
                VersionId = versionId,
                GameDir = Options.GameDir(versionId),
                LogPath = GameLogs.LatestLogPath(Options.GameDir(versionId))
            };
            return GameLogs.ExportReport(Options.GameDir(versionId), null, diag, ctx, Options);
        }

        /// <summary>
        /// 把启动前抛出的异常（解析失败、下载失败、Java 缺失等）转换为统一诊断结果，
        /// 前端捕获异常后直接调用即可展示原因与解决方案。
        /// </summary>
        public DiagnosisResult Explain(Exception ex, string versionId)
        {
            var ctx = new CrashContext
            {
                VersionId = versionId,
                GameDir = string.IsNullOrEmpty(versionId) ? Options.MinecraftDirectory : Options.GameDir(versionId),
                StartFailed = true,
                RequiredJava = string.IsNullOrEmpty(versionId) ? 0 : JavaResolver.RequiredMajorForMc(versionId)
            };
            try { ctx.ActualJava = JavaResolver.Select(Options, null, versionId).Runtime?.MajorVersion ?? 0; }
            catch { }

            var diag = CrashAnalyzer.AnalyzeStartFailure(ex, ctx);
            diag.ReportPath = GameLogs.ExportReport(ctx.GameDir, null, diag, ctx, Options, new[] { ex.ToString() });
            return diag;
        }

        /// <summary>安装（下载）原版游戏本体，返回解析后的版本。</summary>
        public async Task<MinecraftVersion> InstallAsync(string versionId, bool downloadAssets = true, IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            var version = await Versions.ResolveAsync(versionId, saveToDisk: true, progress, ct).ConfigureAwait(false);
            await Installer.InstallAsync(version, downloadAssets, progress, ct).ConfigureAwait(false);
            return version;
        }

        /// <summary>
        /// 外置登录准备：把当前账号的认证基址写入启动设置，并确保 authlib-injector 已下载，
        /// 以便 BuildPlan 注入 -javaagent。非外置账号直接返回。
        /// </summary>
        private async Task PrepareExternalLoginAsync(LaunchSettings settings, IProgress<string> progress,
            CancellationToken ct)
        {
            if (settings == null) return;

            var account = CurrentAccount;
            if (account != null && account.IsExternal && !string.IsNullOrEmpty(account.ExternalAuthBase))
            {
                if (string.IsNullOrEmpty(settings.ExternalAuthBase))
                    settings.ExternalAuthBase = account.ExternalAuthBase;
                settings.UserType = "mojang";
                if (string.IsNullOrEmpty(settings.AccessToken) || settings.AccessToken == "0")
                    settings.AccessToken = account.AccessToken;
                if (string.IsNullOrEmpty(settings.Uuid)) settings.Uuid = account.Uuid;
                if (string.IsNullOrEmpty(settings.PlayerName)) settings.PlayerName = account.Name;
            }

            if (string.IsNullOrEmpty(settings.ExternalAuthBase)) return;

            var info = await Authentication.AuthlibInjector.EnsureAsync(Options, Downloader, false, progress, ct)
                .ConfigureAwait(false);
            settings.AuthlibInjectorJar = info.JarPath;
            if (string.IsNullOrEmpty(settings.AuthlibInjectorPrefetched))
                settings.AuthlibInjectorPrefetched =
                    await Authentication.AuthlibInjector.FetchPrefetchedAsync(settings.ExternalAuthBase, Downloader, ct)
                        .ConfigureAwait(false);
            progress?.Report("外置登录已启用 authlib-injector（" + settings.ExternalAuthBase + "）");
        }

        /// <summary>确保 authlib-injector 已就绪（手动安装/更新用）。</summary>
        public Task<Authentication.AuthlibInjectorInfo> EnsureAuthlibInjectorAsync(bool force = false,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            return Authentication.AuthlibInjector.EnsureAsync(Options, Downloader, force, progress, ct);
        }

        /// <summary>启动游戏（自动安装缺失内容），返回游戏进程。</summary>
        public async Task<Process> LaunchAsync(LaunchSettings settings, bool downloadAssets = true, IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            await PrepareExternalLoginAsync(settings, progress, ct).ConfigureAwait(false);
            var version = await Versions.ResolveAsync(settings.VersionId, saveToDisk: true, progress, ct).ConfigureAwait(false);
            var install = await Installer.InstallAsync(version, downloadAssets, progress, ct).ConfigureAwait(false);
            var plan = Launcher.BuildPlan(version, install, settings);
            progress?.Report("启动命令: " + plan.ToCommandLine());
            return Launcher.Launch(plan);
        }

        /// <summary>
        /// 启动游戏并返回可监控会话：实时输出 + 退出后自动诊断（崩溃原因与解决方案）+ 日志报告。
        /// 客户端只需订阅 session.OutputReceived / session.Exited 或 await session.ExitTask。
        /// </summary>
        public async Task<GameSession> LaunchGameAsync(LaunchSettings settings, bool downloadAssets = true,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            await PrepareExternalLoginAsync(settings, progress, ct).ConfigureAwait(false);
            var version = await Versions.ResolveAsync(settings.VersionId, saveToDisk: true, progress, ct).ConfigureAwait(false);
            var install = await Installer.InstallAsync(version, downloadAssets, progress, ct).ConfigureAwait(false);
            var plan = Launcher.BuildPlan(version, install, settings);
            progress?.Report("启动命令: " + plan.ToCommandLine());
            if (plan.Memory != null && plan.Memory.Notes.Count > 0)
                progress?.Report("内存建议: " + plan.Memory.ToText());
            return Launcher.LaunchSession(plan);
        }

        /// <summary>
        /// 启动前 Mod 预校验（扫描 mods 目录，检测缺失前置与 ID 冲突）。
        /// 返回结果供前端展示；mode 为 Block 且存在错误时应中止启动。
        /// </summary>
        public ModPreflightResult PreflightMods(LaunchSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (settings.PreflightMode == ModPreflightMode.Off) return new ModPreflightResult();
            var gameDir = string.IsNullOrEmpty(settings.GameDirectory)
                ? Options.GameDir(settings.VersionId)
                : settings.GameDirectory;
            return ModPreflight.Run(Options, gameDir);
        }

        /// <summary>按实例启动游戏：自动装配实例级 Java / JVM 参数 / 环境变量，并执行 Mod 预校验。</summary>
        public async Task<GameSession> LaunchInstanceAsync(string instanceId, MinecraftAccount account = null,
            bool downloadAssets = true, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var instance = Instances.Get(instanceId);
            if (instance == null) throw new ArgumentException("实例不存在: " + instanceId, nameof(instanceId));

            var settings = instance.ToLaunchSettings(Options);
            var acc = account ?? CurrentAccount;
            if (acc != null)
            {
                settings.PlayerName = acc.Name;
                settings.Uuid = acc.Uuid;
                settings.AccessToken = acc.AccessToken;
                settings.AuthXuid = acc.Xuid;
                settings.UserType = acc.IsOffline ? "legacy" : "msa";
                settings.ClientId = ResolveClientId();
            }

            if (instance.Config.IntegrityCheck)
            {
                try
                {
                    var version = await Versions.ResolveAsync(instance.Config.VersionId, saveToDisk: true, progress, ct).ConfigureAwait(false);
                    var report = await Integrity.CheckAsync(version, progress, ct).ConfigureAwait(false);
                    if (!report.Ok)
                    {
                        progress?.Report(report.ToText());
                        if (instance.Config.IntegrityRepair)
                        {
                            progress?.Report("正在自动修复损坏/缺失的文件…");
                            report = await Integrity.RepairAsync(version, report, progress, ct).ConfigureAwait(false);
                            progress?.Report(report.ToText());
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    progress?.Report("完整性校验失败（已跳过）: " + ex.Message);
                }
            }

            if (settings.PreflightMode != ModPreflightMode.Off)
            {
                var modsDir = instance.EffectiveModsDir(Options);
                var preflight = ModPreflight.Run(Options, modsDir, instance.Config.Loader);

                if (preflight.HasErrors && instance.Config.AutoInstallDependencies)
                {
                    var missing = ModUpdateService.CollectMissingDependencies(preflight);
                    if (missing.Count > 0)
                    {
                        progress?.Report("检测到 " + missing.Count + " 个缺失前置，正在自动补全…");
                        var deps = await ModUpdates.InstallMissingDependenciesAsync(preflight, instance.Config.Loader,
                            instance.Config.VersionId, modsDir, progress, ct,
                            () => ModPreflight.Run(Options, modsDir, instance.Config.Loader)).ConfigureAwait(false);
                        progress?.Report(deps.ToText());
                        preflight = ModPreflight.Run(Options, modsDir, instance.Config.Loader);
                    }
                }

                if (preflight.Mods.Count > 0 || preflight.Issues.Count > 0)
                    progress?.Report(preflight.ToText());
                if (preflight.HasErrors && settings.PreflightMode == ModPreflightMode.Block)
                    throw new IOException("Mod 预校验未通过，已阻止启动：\n" + preflight.ToText());

                if (instance.Config.ModUpdateCheck && ConfigAllowsModUpdatePrompt())
                {
                    try
                    {
                        var updates = await ModUpdates.CheckUpdatesAsync(preflight, instance.Config.Loader,
                            instance.Config.VersionId, progress, ct).ConfigureAwait(false);
                        if (updates.HasUpdates) progress?.Report(updates.ToText());
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        progress?.Report("模组更新检查失败（已跳过）: " + ex.Message);
                    }
                }
            }

            var session = await LaunchGameAsync(settings, downloadAssets, progress, ct).ConfigureAwait(false);
            instance.MarkPlayed();
            return session;
        }

        /// <summary>是否允许提示模组更新（用户勾选「不再询问」后为 false）。</summary>
        private bool ConfigAllowsModUpdatePrompt()
        {
            if (Config == null) return true;
            if (Config.SkipModUpdatePrompt) return false;
            if (Config.ModUpdatePrompt.HasValue) return Config.ModUpdatePrompt.Value;
            return true;
        }

        /// <summary>设置「启动前是否提示模组更新」；skip=true 表示不再询问（持久化到 config.json）。</summary>
        public void SetModUpdatePrompt(bool enabled, bool skip = false)
        {
            var cfg = Config ?? OxygenConfig.FromOptions(Options);
            cfg.ModUpdatePrompt = enabled;
            cfg.SkipModUpdatePrompt = skip;
            cfg.Save(Options.MinecraftDirectory);
            Config = cfg;
        }

        /// <summary>手动检查指定游戏目录下 Mod 的更新（仅返回提示，不下载）。</summary>
        public async Task<ModUpdateReport> CheckModUpdatesAsync(string gameDir, string loader, string gameVersion,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            var preflight = ModPreflight.Run(Options, gameDir, loader);
            return await ModUpdates.CheckUpdatesAsync(preflight, loader, gameVersion, progress, ct).ConfigureAwait(false);
        }

        /// <summary>手动补全指定游戏目录下缺失的必需前置 Mod（会循环补全新前置自身的依赖）。</summary>
        public async Task<DependencyInstallResult> InstallMissingModDependenciesAsync(string gameDir, string loader,
            string gameVersion, IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            var modsDir = Path.Combine(gameDir ?? "", "mods");
            var preflight = ModPreflight.Run(Options, gameDir, loader);
            return await ModUpdates.InstallMissingDependenciesAsync(preflight, loader, gameVersion, modsDir, progress, ct,
                () => ModPreflight.Run(Options, gameDir, loader)).ConfigureAwait(false);
        }

        // ===== 文件完整性校验与修复 =====

        /// <summary>校验某个版本的文件完整性（libraries / assets / 客户端 jar）。</summary>
        public async Task<IntegrityReport> CheckIntegrityAsync(string versionId, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var version = await Versions.ResolveAsync(versionId, saveToDisk: true, progress, ct).ConfigureAwait(false);
            return await Integrity.CheckAsync(version, progress, ct).ConfigureAwait(false);
        }

        /// <summary>校验并自动修复（缺失或损坏的文件重新下载）。</summary>
        public async Task<IntegrityReport> RepairIntegrityAsync(string versionId, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var version = await Versions.ResolveAsync(versionId, saveToDisk: true, progress, ct).ConfigureAwait(false);
            return await Integrity.RepairAsync(version, null, progress, ct).ConfigureAwait(false);
        }

        // ===== 存档 / 游戏目录备份 =====

        /// <summary>备份存档到 &lt;gameDir&gt;/Oxygen/backup/world/&lt;版本&gt;/saves.zip。</summary>
        public BackupResult BackupWorlds(string gameDir, string versionId, IEnumerable<string> worlds = null,
            IProgress<string> progress = null)
        {
            return Backups.CreateWorldBackup(gameDir, versionId, worlds, progress);
        }

        /// <summary>备份整个游戏目录（可选同时保存当前版本设置）。</summary>
        public BackupResult BackupGame(string gameDir, string versionId, bool includeVersionSettings = false,
            IProgress<string> progress = null)
        {
            return Backups.CreateGameBackup(gameDir, versionId, includeVersionSettings, progress);
        }

        /// <summary>列出某个游戏目录下的全部备份。</summary>
        public List<BackupEntry> ListBackups(string gameDir)
        {
            return Backups.ListBackups(gameDir);
        }

        /// <summary>恢复世界备份；目标已存在时按 (原名).backup{N} 轮转，绝不覆盖。</summary>
        public RestoreResult RestoreWorldBackup(string zipPath, string gameDir, IProgress<string> progress = null)
        {
            return Backups.RestoreWorldBackup(zipPath, gameDir, progress);
        }

        /// <summary>恢复游戏备份；目标已存在时按 (原名).backup{N} 轮转，绝不覆盖。</summary>
        public RestoreResult RestoreGameBackup(string zipPath, string gameDir, IProgress<string> progress = null)
        {
            return Backups.RestoreGameBackup(zipPath, gameDir, progress);
        }

        /// <summary>删除指定备份文件。</summary>
        public bool DeleteBackup(string zipPath)
        {
            return Backups.Delete(zipPath);
        }

        /// <summary>删除指定备份文件；失败时通过 reason 说明原因（如被其它增量备份依赖）。</summary>
        public bool DeleteBackup(string zipPath, out string reason)
        {
            return Backups.Delete(zipPath, out reason);
        }

        // ===== servers.dat 服务器列表 =====

        /// <summary>读取 &lt;gameDir&gt;/servers.dat（与游戏内列表完全兼容）。</summary>
        public ServerList LoadServers(string gameDir)
        {
            return ServerList.Load(gameDir);
        }

        /// <summary>一次性查询多个服务器状态（并发）。</summary>
        public Task<List<ServerStatus>> PingServersAsync(IEnumerable<string> addresses,
            int protocolVersion = ServerPinger.DefaultProtocol, CancellationToken ct = default(CancellationToken))
        {
            return ServerPinger.PingAllAsync(addresses, protocolVersion, ct);
        }

        /// <summary>查询 servers.dat 中全部服务器的状态。</summary>
        public async Task<List<ServerStatus>> PingServerListAsync(string gameDir,
            int protocolVersion = ServerPinger.DefaultProtocol, CancellationToken ct = default(CancellationToken))
        {
            var list = ServerList.Load(gameDir);
            var addresses = list.Entries.Where(e => !e.Hidden).Select(e => e.Ip).ToList();
            return await ServerPinger.PingAllAsync(addresses, protocolVersion, ct).ConfigureAwait(false);
        }

        // ===== 基岩版服务器 ping =====

        /// <summary>ping 单个基岩版服务器（RakNet UDP，默认端口 19132）。</summary>
        public Task<BedrockServerStatus> PingBedrockServerAsync(string address, int timeoutMs = 3000,
            CancellationToken ct = default(CancellationToken))
        {
            return BedrockPinger.PingAsync(address, timeoutMs, ct);
        }

        /// <summary>一次性查看多个基岩版服务器状态（并发）。</summary>
        public Task<List<BedrockServerStatus>> PingBedrockServersAsync(IEnumerable<string> addresses,
            int timeoutMs = 3000, CancellationToken ct = default(CancellationToken))
        {
            return BedrockPinger.PingAllAsync(addresses, timeoutMs, ct);
        }

        // ===== 实例导出 / 导入 =====

        /// <summary>导出实例为 zip（默认落到 &lt;mc&gt;/Oxygen/exports/&lt;id&gt;-&lt;时间&gt;.zip）。</summary>
        public InstanceExportResult ExportInstance(string instanceId, string destPath = null,
            IProgress<string> progress = null)
        {
            return Instances.Export(instanceId, destPath, progress);
        }

        /// <summary>从 zip 导入实例（返回新实例；newName 可覆盖显示名）。</summary>
        public Instance ImportInstance(string zipPath, string newName = null, IProgress<string> progress = null)
        {
            return Instances.Import(zipPath, newName, progress);
        }

        /// <summary>把实例导出为 Modrinth 整合包（.mrpack），可直接分享。</summary>
        public Task<ModpackExportResult> ExportInstanceAsMrpackAsync(string instanceId, string destPath = null,
            string summary = null, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var inst = Instances.Get(instanceId);
            if (inst == null) throw new ArgumentException("实例不存在: " + instanceId, nameof(instanceId));
            return ModpackExporter.ExportAsync(Downloader, inst.Directory, inst.Name, inst.Config.VersionId,
                inst.Config.Loader, inst.Config.LoaderVersion, destPath, summary, progress, ct);
        }

        /// <summary>列出某个 mods 目录中的 Mod 及其启用状态。</summary>
        public List<ModFileInfo> ListMods(string modsDir)
        {
            return ModToggle.List(modsDir);
        }

        /// <summary>启用 / 禁用某个 Mod（改名 .jar ↔ .jar.disabled）。</summary>
        public bool SetModEnabled(string modsDir, string fileName, bool enabled)
        {
            return ModToggle.SetEnabled(modsDir, fileName, enabled);
        }

        /// <summary>启用 / 禁用实例中的 Mod。</summary>
        public bool SetInstanceModEnabled(string instanceId, string fileName, bool enabled)
        {
            var inst = Instances.Get(instanceId);
            if (inst == null) throw new ArgumentException("实例不存在: " + instanceId, nameof(instanceId));
            return ModToggle.SetEnabled(inst.EffectiveModsDir(Options), fileName, enabled);
        }

        // ===== 启动日志（结构化记录） =====

        /// <summary>列举某个游戏目录下最近的启动记录（launch-*.json，按时间倒序）。</summary>
        public List<Diagnostics.LaunchLogRecord> ListLaunchLogs(string gameDir, int max = 20)
        {
            return Diagnostics.LaunchLog.ListRecent(Path.Combine(gameDir ?? "", "Oxygen", "logs"), max);
        }

        /// <summary>读取一条启动记录。</summary>
        public Diagnostics.LaunchLogRecord ReadLaunchLog(string path)
        {
            return Diagnostics.LaunchLog.Load(path);
        }

        /// <summary>清理启动记录，只保留最近 keep 条。</summary>
        public int PruneLaunchLogs(string gameDir, int keep = 50)
        {
            return Diagnostics.LaunchLog.Prune(Path.Combine(gameDir ?? "", "Oxygen", "logs"), keep);
        }
    }
}