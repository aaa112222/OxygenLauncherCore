using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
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

        public OxygenClient(LauncherOptions options = null)
        {
            Options = options ?? new LauncherOptions();

            // 读取 <mc>/Oxygen/config.json（Java 选择、版本隔离、下载源等用户偏好）。
            // 显式传入的选项优先：只有未显式指定的项才会被配置覆盖。
            if (Options.UseConfigFile)
            {
                try { Config = OxygenConfig.Load(Options.MinecraftDirectory); Config.ApplyTo(Options); }
                catch { /* 配置文件损坏或无权限时按默认值运行 */ }
            }

            Downloader = new Downloader(Options.Mirror)
            {
                MaxConnectionsPerFile = Math.Max(1, Options.MaxDownloadThreads),
                MaxParallelFiles = Math.Max(1, Options.MaxParallelDownloads)
            };
            Versions = new VersionResolver(Options, Downloader);
            Installer = new MinecraftInstaller(Options, Downloader);
            Launcher = new Launcher(Options);
            Loaders = new LoaderInstaller(Options, Downloader);
            Modrinth = new ModrinthClient(Options, Downloader);
            CurseForge = new CurseForgeClient(Options, Downloader);
            Modpacks = new ModpackInstaller(Options, Downloader);
        }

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
    }
}