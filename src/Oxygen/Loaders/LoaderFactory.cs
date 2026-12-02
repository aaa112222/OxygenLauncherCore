using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Oxygen.Loaders
{
    /// <summary>加载器安装门面：按类型路由到对应安装器。</summary>
    public class LoaderInstaller
    {
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;
        private readonly MetaProfileInstaller _fabric;
        private readonly MetaProfileInstaller _quilt;
        private readonly ForgeInstaller _forge;
        private readonly OptiFineInstaller _optifine;

        public LoaderInstaller(LauncherOptions options, Downloader downloader)
        {
            _options = options;
            _downloader = downloader;
            _fabric = new MetaProfileInstaller("Fabric", "https://meta.fabricmc.net/v2",
                "/versions/loader/{mc}", "/versions/loader/{mc}/{loader}/profile/json", options, downloader);
            _quilt = new MetaProfileInstaller("Quilt", "https://meta.quiltmc.org/v3",
                "/versions/loader/{mc}", "/versions/loader/{mc}/{loader}/profile/json", options, downloader);
            _forge = new ForgeInstaller(options, downloader);
            _optifine = new OptiFineInstaller(options, downloader);
        }

        public async Task<List<string>> GetLoaderVersionsAsync(LoaderType type, string mcVersion, CancellationToken ct = default(CancellationToken))
        {
            switch (type)
            {
                case LoaderType.Fabric: return await _fabric.GetLoaderVersionsAsync(mcVersion, ct).ConfigureAwait(false);
                case LoaderType.Quilt: return await _quilt.GetLoaderVersionsAsync(mcVersion, ct).ConfigureAwait(false);
                default: throw new NotSupportedException(type + " 不支持版本列表查询");
            }
        }

        /// <summary>安装加载器，返回可启动的版本 id。</summary>
        public async Task<string> InstallAsync(LoaderType type, string mcVersion, string loaderVersion, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            switch (type)
            {
                case LoaderType.Fabric: return await _fabric.InstallAsync(mcVersion, loaderVersion, progress, ct).ConfigureAwait(false);
                case LoaderType.Quilt: return await _quilt.InstallAsync(mcVersion, loaderVersion, progress, ct).ConfigureAwait(false);
                case LoaderType.Forge:
                    if (string.IsNullOrEmpty(loaderVersion)) throw new ArgumentNullException(nameof(loaderVersion), "Forge 需要指定版本，例如 47.2.0");
                    return await _forge.InstallForgeAsync(mcVersion, loaderVersion, progress, ct).ConfigureAwait(false);
                case LoaderType.NeoForge:
                    if (string.IsNullOrEmpty(loaderVersion)) throw new ArgumentNullException(nameof(loaderVersion), "NeoForge 需要指定版本，例如 20.4.237");
                    return await _forge.InstallNeoForgeAsync(mcVersion, loaderVersion, progress, ct).ConfigureAwait(false);
                case LoaderType.OptiFine:
                    return await _optifine.InstallAsync(mcVersion, loaderVersion, progress, ct).ConfigureAwait(false);
                default:
                    throw new NotSupportedException(type.ToString());
            }
        }
    }
}