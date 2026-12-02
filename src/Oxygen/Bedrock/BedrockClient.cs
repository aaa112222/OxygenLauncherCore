using System;
using System.Collections.Generic;
using System.IO;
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

        public BedrockClient(LauncherOptions options, Downloader downloader)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            Versions = new BedrockVersionProvider(options, downloader);
            Launcher = new BedrockLauncher(options);
        }

        public BedrockVersionProvider Versions { get; }
        public BedrockLauncher Launcher { get; }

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

        /// <summary>列出所有可用版本（已下载的隔离版 + 已导入的商店版）。</summary>
        public List<BedrockVersion> ListInstalled()
        {
            var list = new List<BedrockVersion>();
            list.AddRange(Versions.ListIsolated());
            list.AddRange(Versions.ListImported());
            return list;
        }
    }
}