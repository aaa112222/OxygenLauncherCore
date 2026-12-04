using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Oxygen.Bedrock
{
    /// <summary>
    /// 基岩版（MCBE）门面：版本清单 / 下载 / 商店版导入 / Xbox 认证 / 启动 / 崩溃诊断。
    /// 与 Java 版链路完全独立，互不影响。
    /// </summary>
    public class BedrockClient
    {
        private readonly LauncherOptions _options;
        private readonly string _rootDir;

        public BedrockClient(LauncherOptions options, Downloader downloader)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            Versions = new BedrockVersionProvider(options, downloader);
            Launcher = new BedrockLauncher(options);
            _rootDir = options.BedrockDirectory ?? Versions.RootDir;
            Accounts = new BedrockAccountService(_rootDir, ResolveClientId, () => Endpoints);
            Loaders = new BedrockLoaderManager(_rootDir, options, downloader);
            Servers = BedrockServerList.Load(_rootDir);
        }

        public BedrockVersionProvider Versions { get; }
        public BedrockLauncher Launcher { get; }

        /// <summary>基岩版账号与 Xbox 票据（多账号：列表 + 切换）。</summary>
        public BedrockAccountService Accounts { get; }

        /// <summary>基岩版服务器列表（&lt;bedrock&gt;/servers.json，可保存多个并批量 ping）。</summary>
        public BedrockServerList Servers { get; }

        /// <summary>加载器部署（LeviLamina / BLoader，事务式安装 + 回滚）。</summary>
        public BedrockLoaderManager Loaders { get; }

        private string ResolveClientId()
        {
            if (!string.IsNullOrWhiteSpace(_options.AuthClientId)) return _options.AuthClientId;
            if (_options.Config != null && !string.IsNullOrWhiteSpace(_options.Config.AuthClientId))
                return _options.Config.AuthClientId;
            return null;
        }

        /// <summary>检测本机基岩版 Appx 包（区分旧 UWP 与新 GDK），只读不修改系统。</summary>
        public List<BedrockPackageInfo> DetectPackages()
        {
            return BedrockPackages.Detect();
        }

        /// <summary>强制刷新版本清单（远程可配 → 本地缓存 → 本机版本）。</summary>
        public Task<BedrockVersionManifest> RefreshManifestAsync(IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            return Versions.RefreshManifestAsync(progress, ct);
        }

        /// <summary>把安装包解到独立实例目录（同名实例会被替换，商店版不受影响）。</summary>
        public BedrockVersion ImportPackageToInstance(string packagePath, string instanceName, string version = null,
            IProgress<string> progress = null)
        {
            return Versions.ImportPackageToInstance(packagePath, instanceName, version, progress);
        }

        /// <summary>部署加载器；失败会自动回滚，保留用户 mods / config。</summary>
        public BedrockLoaderResult DeployLoader(BedrockVersion version, BedrockLoaderOptions loaderOptions,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            return Loaders.Deploy(version, loaderOptions, progress, ct);
        }

        /// <summary>当前生效的认证端点（含可选中转）。</summary>
        public AuthEndpoints Endpoints
        {
            get
            {
                if (_options.AuthEndpoints != null) return _options.AuthEndpoints;
                if (_options.Config != null) return _options.Config.BuildAuthEndpoints();
                return AuthEndpoints.Default();
            }
        }

        /// <summary>获取版本清单。</summary>
        public Task<BedrockVersionManifest> GetManifestAsync(IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            return Versions.GetManifestAsync(progress, ct);
        }

        /// <summary>下载并安装隔离版。</summary>
        public Task<BedrockVersion> InstallAsync(BedrockVersion version, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            return Versions.InstallIsolatedAsync(version, progress, ct);
        }

        /// <summary>按版本号在清单中查找并安装。</summary>
        public async Task<BedrockVersion> InstallByVersionAsync(string versionText, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var manifest = await Versions.GetManifestAsync(progress, ct).ConfigureAwait(false);
            var target = manifest.Versions.Find(v =>
                string.Equals(v.Version, versionText, StringComparison.OrdinalIgnoreCase));
            if (target == null)
                throw new IOException("清单中不存在基岩版 " + versionText);
            return await Versions.InstallIsolatedAsync(target, progress, ct).ConfigureAwait(false);
        }

        /// <summary>导入已安装的商店版。</summary>
        public BedrockVersion ImportStore(string installDirectory, string version = null)
        {
            return Versions.ImportStore(installDirectory, version);
        }

        /// <summary>从本地安装包（.msix/.appx/.msixbundle/.zip）安装隔离版，无需微软商店。</summary>
        public BedrockVersion InstallFromPackage(string packagePath, string version = null, IProgress<string> progress = null)
        {
            return Versions.InstallFromPackage(packagePath, version, progress);
        }

        /// <summary>从直链下载安装包并安装隔离版，无需微软商店。</summary>
        public Task<BedrockVersion> InstallFromUrlAsync(string url, string version = null, string sha256 = null,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            return Versions.InstallFromUrlAsync(url, version, sha256, progress, ct);
        }

        /// <summary>扫描 WindowsApps 自动发现本机已安装的商店版。</summary>
        public List<BedrockVersion> DetectStoreInstallations()
        {
            return Versions.DetectStoreInstallations();
        }

        /// <summary>基岩版 Xbox 认证（XBL → XSTS(http://xboxlive.com) → 多人游戏证书链）。</summary>
        public Task<BedrockCredentials> LoginAsync(string msaAccessToken, string identityPublicKey = null,
            CancellationToken ct = default(CancellationToken))
        {
            return BedrockAuth.LoginAsync(msaAccessToken, Endpoints, identityPublicKey, ct);
        }

        /// <summary>启动基岩版并返回可监控会话。</summary>
        public BedrockSession Launch(BedrockVersion version, BedrockLaunchSettings settings = null, string logDir = null)
        {
            var plan = Launcher.BuildPlan(version, settings);
            return Launcher.Launch(plan, logDir ?? settings?.LogDir);
        }

        /// <summary>分析最近一次基岩版日志。</summary>
        public BedrockDiagnosis AnalyzeLastCrash(string logDir = null, bool crashed = false)
        {
            return BedrockCrashAnalyzer.AnalyzeLatest(logDir, crashed);
        }

        /// <summary>列出所有可用版本（已下载的隔离版 + 手动导入的实例 + 已导入的商店版）。</summary>
        public List<BedrockVersion> ListInstalled()
        {
            return Versions.ListInstalled();
        }

        /// <summary>ping 单个基岩版服务器（RakNet UDP，默认端口 19132）。</summary>
        public Task<BedrockServerStatus> PingServerAsync(string address, int timeoutMs = 3000,
            CancellationToken ct = default(CancellationToken))
        {
            return BedrockPinger.PingAsync(address, timeoutMs, ct);
        }

        /// <summary>一次性查看多个基岩版服务器状态（并发）。</summary>
        public Task<List<BedrockServerStatus>> PingServersAsync(IEnumerable<string> addresses, int timeoutMs = 3000,
            CancellationToken ct = default(CancellationToken))
        {
            return BedrockPinger.PingAllAsync(addresses, timeoutMs, ct);
        }

        /// <summary>查询已保存的服务器列表中所有（未隐藏的）服务器状态，返回名称与状态一一对应。</summary>
        public async Task<List<BedrockServerPingResult>> PingSavedServersAsync(int timeoutMs = 3000,
            CancellationToken ct = default(CancellationToken))
        {
            Servers.Reload();
            var entries = Servers.Entries.Where(e => !e.Hidden).ToList();
            if (entries.Count == 0) return new List<BedrockServerPingResult>();

            var statuses = await BedrockPinger.PingAllAsync(entries.Select(e => e.Address), timeoutMs, ct)
                .ConfigureAwait(false);

            var results = new List<BedrockServerPingResult>();
            for (int i = 0; i < entries.Count; i++)
            {
                results.Add(new BedrockServerPingResult
                {
                    Server = entries[i],
                    Status = i < statuses.Count ? statuses[i] : null
                });
            }
            return results;
        }
    }
}