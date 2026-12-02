using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Oxygen.Authentication;
using Oxygen.Loaders;
using Oxygen.Mods;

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

        /// <summary>登出并删除已保存的账号（含 refresh_token）。</summary>
        public void Logout()
        {
            Accounts.Clear();
            CurrentAccount = null;
            var handler = AccountChanged;
            if (handler != null) handler(this, null);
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

        /// <summary>启动游戏（自动安装缺失内容），返回游戏进程。</summary>
        public async Task<Process> LaunchAsync(LaunchSettings settings, bool downloadAssets = true, IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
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

            if (settings.PreflightMode != ModPreflightMode.Off)
            {
                var preflight = ModPreflight.Run(Options, instance.EffectiveModsDir(Options), instance.Config.Loader);
                if (preflight.Mods.Count > 0 || preflight.Issues.Count > 0)
                    progress?.Report(preflight.ToText());
                if (preflight.HasErrors && settings.PreflightMode == ModPreflightMode.Block)
                    throw new IOException("Mod 预校验未通过，已阻止启动：\n" + preflight.ToText());
            }

            var session = await LaunchGameAsync(settings, downloadAssets, progress, ct).ConfigureAwait(false);
            instance.MarkPlayed();
            return session;
        }
    }
}