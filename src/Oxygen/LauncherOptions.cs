using System;
using System.IO;

namespace Oxygen
{
    public class LauncherOptions
    {
        private Mirror _mirror = Mirror.Official();
        private ProxySettings _proxy = new ProxySettings { Mode = "system" };

        /// <summary>.minecraft 目录（默认 %APPDATA%\.minecraft）。</summary>
        public string MinecraftDirectory { get; set; }

        /// <summary>Java 可执行文件路径；为 null 时按版本自动探测。</summary>
        public string JavaExecutable { get; set; }

        /// <summary>版本清单 JSON 地址（可指向镜像）。</summary>
        public string VersionManifestUrl { get; set; } = "https://launchermeta.mojang.com/mc/game/version_manifest_v2.json";

        /// <summary>CurseForge API Key；为空时依次读取配置文件与环境变量 CURSEFORGE_API_KEY。绝不硬编码。</summary>
        public string CurseForgeApiKey { get; set; }

        /// <summary>微软登录所用 Azure 应用 client_id（公开标识，非密钥）；为空则无法进行正版登录。</summary>
        public string AuthClientId { get; set; }

        /// <summary>认证接口端点（可设置中转地址应对国内网络超时）；为 null 时使用官方地址。</summary>
        public AuthEndpoints AuthEndpoints { get; set; }

        /// <summary>网络代理设置（system/none/custom）；默认读取系统代理。</summary>
        public ProxySettings Proxy
        {
            get { return _proxy; }
            set
            {
                _proxy = value ?? new ProxySettings { Mode = "system" };
                if (value != null) _proxy.MarkSpecified();
            }
        }

        /// <summary>调用方是否显式指定了代理（供配置文件加载时判断优先级）。</summary>
        public bool ProxySpecified => _proxy != null && _proxy.Specified;

        /// <summary>由配置文件设置代理，不标记为显式指定。</summary>
        public void SetProxyFromConfig(ProxySettings proxy)
        {
            if (proxy != null) _proxy = proxy;
        }

        /// <summary>单文件下载的最大并发连接数（HTTP Range 分块），默认 4。设为 1 则禁用分块。</summary>
        public int MaxDownloadThreads { get; set; } = 4;

        /// <summary>批量下载时同时进行的文件数量，默认 6。</summary>
        public int MaxParallelDownloads { get; set; } = 6;

        /// <summary>版本隔离：为 true 时每个版本使用独立的游戏目录（versions/&lt;id&gt;），存档/模组/配置互不影响。</summary>
        public bool VersionIsolation { get; set; }

        /// <summary>下载源；赋值后 ConfigMirror 不会覆盖（显式传入优先于配置文件）。</summary>
        public Mirror Mirror
        {
            get { return _mirror; }
            set
            {
                _mirror = value;
                MirrorSpecified = value != null;
            }
        }

        /// <summary>调用方是否显式指定了下载源（供配置文件加载时判断优先级）。</summary>
        public bool MirrorSpecified { get; private set; }

        /// <summary>由配置文件设置下载源，不标记为显式指定，便于后续配置覆盖。</summary>
        public void SetMirrorFromConfig(Mirror mirror)
        {
            if (mirror != null) _mirror = mirror;
        }

        /// <summary>已加载的配置文件（&lt;mc&gt;/Oxygen/config.json），供 Java 选择等读取用户偏好；可为 null。</summary>
        public OxygenConfig Config { get; set; }

        /// <summary>是否自动读取 &lt;mc&gt;/Oxygen/config.json（OxygenClient 创建时生效）。</summary>
        public bool UseConfigFile { get; set; } = true;

        public LauncherOptions()
        {
            MinecraftDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
            BedrockDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Oxygen", "bedrock");
        }

        /// <summary>基岩版（MCBE）独立安装目录（隔离版下载到此处）。</summary>
        public string BedrockDirectory { get; set; }

        /// <summary>基岩版版本清单地址；为空时完全使用本地清单（远程可配 + 本地缓存 + 本机版本合成）。</summary>
        public string BedrockManifestUrl { get; set; }

        /// <summary>lip（LeviLamina 包管理器）下载地址；为空使用内置候选。</summary>
        public string BedrockLipUrl { get; set; }

        /// <summary>BLoader 安装包地址（zip）。</summary>
        public string BedrockBLoaderUrl { get; set; }

        /// <summary>外置登录（LittleSkin 等第三方 Yggdrasil）认证基址。</summary>
        public string ExternalAuthBase { get; set; }

        /// <summary>authlib-injector 元数据地址（默认官方 latest.json）；外置登录启动时用于自动下载注入器。</summary>
        public string AuthlibInjectorUrl { get; set; }

        /// <summary>authlib-injector jar 缓存目录（&lt;mc&gt;/Oxygen/authlib-injector）。</summary>
        public string AuthlibInjectorDir => Path.Combine(ConfigDir, "authlib-injector");

        /// <summary>实例根目录（&lt;mc&gt;/Oxygen/instances）。</summary>
        public string InstancesDir => Path.Combine(ConfigDir, "instances");

        /// <summary>自动下载的 Java 运行时目录（&lt;mc&gt;/runtime）。</summary>
        public string JavaInstallDir => RuntimesDir;

        public string VersionsDir => Path.Combine(MinecraftDirectory, "versions");
        public string LibrariesDir => Path.Combine(MinecraftDirectory, "libraries");
        public string AssetsDir => Path.Combine(MinecraftDirectory, "assets");
        public string ModsDir => Path.Combine(MinecraftDirectory, "mods");
        public string ShaderpacksDir => Path.Combine(MinecraftDirectory, "shaderpacks");
        public string ResourcepacksDir => Path.Combine(MinecraftDirectory, "resourcepacks");
        public string ModpacksDir => Path.Combine(MinecraftDirectory, "modpacks");
        public string RuntimesDir => Path.Combine(MinecraftDirectory, "runtime");

        /// <summary>Oxygen 配置目录（&lt;mc&gt;/Oxygen）。</summary>
        public string ConfigDir => Path.Combine(MinecraftDirectory, "Oxygen");

        public string VersionDir(string id) => Path.Combine(VersionsDir, id);
        public string VersionJsonPath(string id) => Path.Combine(VersionsDir, id, id + ".json");
        public string ClientJarPath(string id) => Path.Combine(VersionsDir, id, id + ".jar");

        /// <summary>某个版本实际的游戏目录（版本隔离开启时为 versions/&lt;id&gt;）。</summary>
        public string GameDir(string versionId)
        {
            if (VersionIsolation && !string.IsNullOrEmpty(versionId))
                return Path.Combine(VersionsDir, versionId);
            return MinecraftDirectory;
        }

        /// <summary>某个版本的 mods 目录（随版本隔离变化）。</summary>
        public string ModsDirFor(string versionId) => Path.Combine(GameDir(versionId), "mods");
    }
}