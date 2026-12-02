using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace Oxygen
{
    /// <summary>
    /// 用户偏好配置，保存在 &lt;.minecraft&gt;/Oxygen/config.json。
    /// 主要存放：Java 版本选择、版本隔离、下载源（镜像/官方）、并发数、CurseForge API Key 等。
    /// 所有字段均可由客户端读写，核心不内置任何密钥。
    /// </summary>
    public class OxygenConfig
    {
        public const string FileName = "config.json";

        /// <summary>下载源：official（Mojang 官方，海外用户）| bmclapi（默认，国内镜像）| custom（自定义前缀表）。</summary>
        [JsonProperty("downloadSource")] public string DownloadSource { get; set; } = "bmclapi";

        /// <summary>自定义下载源前缀映射（DownloadSource = custom 时生效）。</summary>
        [JsonProperty("customMirror")] public Dictionary<string, string> CustomMirror { get; set; }

        /// <summary>版本隔离：每个版本使用独立游戏目录。</summary>
        [JsonProperty("versionIsolation")] public bool? VersionIsolation { get; set; }

        /// <summary>全局 Java 路径；为空则自动探测。</summary>
        [JsonProperty("javaPath")] public string JavaPath { get; set; }

        /// <summary>按版本指定 Java 路径，键为版本 id（如 1.8.9、1.20.1-forge-47.2.0）。</summary>
        [JsonProperty("javaByVersion")] public Dictionary<string, string> JavaByVersion { get; set; }

        /// <summary>强制使用的 Java 主版本（如 8/11/17/21/23）；为 0 或空表示按版本自动推断。</summary>
        [JsonProperty("javaMajor")] public int? JavaMajor { get; set; }

        /// <summary>CurseForge API Key；由用户自行填写，核心不硬编码。</summary>
        [JsonProperty("curseForgeApiKey")] public string CurseForgeApiKey { get; set; }

        /// <summary>
        /// 微软登录所用的 Azure 应用 client_id。这是公开标识符（不是密钥，无 client_secret），
        /// 由使用者自行注册后填入；核心不内置任何账号相关凭据。
        /// </summary>
        [JsonProperty("authClientId")] public string AuthClientId { get; set; }

        /// <summary>单文件并发连接数（HTTP Range 分块）。</summary>
        [JsonProperty("maxDownloadThreads")] public int? MaxDownloadThreads { get; set; }

        /// <summary>同时下载的文件数。</summary>
        [JsonProperty("maxParallelDownloads")] public int? MaxParallelDownloads { get; set; }

        /// <summary>版本清单地址（默认 Mojang 官方，可改为镜像地址）。</summary>
        [JsonProperty("versionManifestUrl")] public string VersionManifestUrl { get; set; }

        /// <summary>是否自动计算内存（true 时忽略 min/maxMemoryMb 之外的自动建议）。</summary>
        [JsonProperty("autoMemory")] public bool? AutoMemory { get; set; }

        /// <summary>手动指定的最小堆内存（MB）；为空则按自动建议。</summary>
        [JsonProperty("minMemoryMb")] public int? MinMemoryMb { get; set; }

        /// <summary>手动指定的最大堆内存（MB）；为空则按机器与模组数量自动计算。</summary>
        [JsonProperty("maxMemoryMb")] public int? MaxMemoryMb { get; set; }

        public static string PathFor(string minecraftDir)
        {
            return Path.Combine(minecraftDir ?? "", "Oxygen", FileName);
        }

        /// <summary>读取配置；文件不存在时返回默认配置并按需写盘。</summary>
        public static OxygenConfig Load(string minecraftDir, bool createIfMissing = true)
        {
            var path = PathFor(minecraftDir);
            OxygenConfig cfg = null;
            try
            {
                if (File.Exists(path))
                    cfg = JsonConvert.DeserializeObject<OxygenConfig>(File.ReadAllText(path, Encoding.UTF8));
            }
            catch { /* 配置损坏时回退默认值 */ }

            if (cfg == null)
            {
                cfg = new OxygenConfig();
                if (createIfMissing)
                {
                    try { cfg.Save(minecraftDir); } catch { /* 只读目录忽略 */ }
                }
            }
            cfg.Normalize();
            return cfg;
        }

        /// <summary>写回配置文件（自动创建 Oxygen 目录）。</summary>
        public void Save(string minecraftDir)
        {
            var path = PathFor(minecraftDir);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Util.EnsureDirectory(dir);
            var json = JsonConvert.SerializeObject(this, Formatting.Indented);
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }

        private void Normalize()
        {
            if (string.IsNullOrWhiteSpace(DownloadSource)) DownloadSource = "bmclapi";
            if (CustomMirror == null) CustomMirror = new Dictionary<string, string>();
            if (JavaByVersion == null) JavaByVersion = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (MaxDownloadThreads.HasValue && MaxDownloadThreads.Value < 1) MaxDownloadThreads = 1;
            if (MaxParallelDownloads.HasValue && MaxParallelDownloads.Value < 1) MaxParallelDownloads = 1;
            if (JavaMajor.HasValue && JavaMajor.Value <= 0) JavaMajor = null;
            if (MaxMemoryMb.HasValue && MaxMemoryMb.Value < 512) MaxMemoryMb = null;
            if (MinMemoryMb.HasValue && MinMemoryMb.Value < 256) MinMemoryMb = null;
            if (MinMemoryMb.HasValue && MaxMemoryMb.HasValue && MinMemoryMb.Value > MaxMemoryMb.Value)
                MinMemoryMb = MaxMemoryMb;
        }

        /// <summary>恢复默认配置并写盘（保留配置目录，仅重置内容）。</summary>
        public static OxygenConfig Reset(string minecraftDir)
        {
            var cfg = new OxygenConfig();
            cfg.Normalize();
            cfg.Save(minecraftDir);
            return cfg;
        }

        /// <summary>按配置生成下载源。</summary>
        public Mirror BuildMirror()
        {
            switch ((DownloadSource ?? "").Trim().ToLowerInvariant())
            {
                case "official":
                case "mojang":
                    return Mirror.Official();

                case "custom":
                    var m = new Mirror { Name = "custom" };
                    if (CustomMirror != null)
                        foreach (var kv in CustomMirror)
                            if (!string.IsNullOrEmpty(kv.Key) && !string.IsNullOrEmpty(kv.Value))
                                m.PrefixMap[kv.Key] = kv.Value;
                    return m;

                case "bmclapi":
                case "bmcl":
                default:
                    return Mirror.Bmclapi();
            }
        }

        /// <summary>把配置应用到启动器选项；显式传入的选项优先（下载源、Java 路径、并发数）。</summary>
        public void ApplyTo(LauncherOptions options)
        {
            if (options == null) return;
            options.Config = this;

            if (!options.MirrorSpecified) options.SetMirrorFromConfig(BuildMirror());

            if (string.IsNullOrEmpty(options.JavaExecutable) && !string.IsNullOrEmpty(JavaPath))
                options.JavaExecutable = JavaPath;

            if (VersionIsolation.HasValue) options.VersionIsolation = VersionIsolation.Value;

            if (string.IsNullOrEmpty(options.CurseForgeApiKey) && !string.IsNullOrEmpty(CurseForgeApiKey))
                options.CurseForgeApiKey = CurseForgeApiKey;

            if (string.IsNullOrEmpty(options.AuthClientId) && !string.IsNullOrEmpty(AuthClientId))
                options.AuthClientId = AuthClientId;

            if (MaxDownloadThreads.HasValue && options.MaxDownloadThreads == 4)
                options.MaxDownloadThreads = MaxDownloadThreads.Value;

            if (MaxParallelDownloads.HasValue && options.MaxParallelDownloads == 6)
                options.MaxParallelDownloads = MaxParallelDownloads.Value;

            if (!string.IsNullOrEmpty(VersionManifestUrl) &&
                options.VersionManifestUrl == "https://launchermeta.mojang.com/mc/game/version_manifest_v2.json")
                options.VersionManifestUrl = VersionManifestUrl;
        }

        /// <summary>从当前选项反推配置（便于客户端首次生成配置文件）。</summary>
        public static OxygenConfig FromOptions(LauncherOptions options)
        {
            var cfg = new OxygenConfig();
            if (options == null) return cfg;
            cfg.DownloadSource = (options.Mirror?.Name ?? "bmclapi").ToLowerInvariant();
            if (cfg.DownloadSource == "custom" && options.Mirror != null)
                cfg.CustomMirror = new Dictionary<string, string>(options.Mirror.PrefixMap);
            cfg.VersionIsolation = options.VersionIsolation;
            cfg.JavaPath = options.JavaExecutable;
            cfg.CurseForgeApiKey = options.CurseForgeApiKey;
            cfg.AuthClientId = options.AuthClientId;
            cfg.MaxDownloadThreads = options.MaxDownloadThreads;
            cfg.MaxParallelDownloads = options.MaxParallelDownloads;
            cfg.VersionManifestUrl = options.VersionManifestUrl;
            return cfg;
        }

        /// <summary>按版本取用户指定的 Java 路径（全局或按版本覆盖），无则返回 null。</summary>
        public string GetJavaForVersion(string versionId)
        {
            if (!string.IsNullOrEmpty(versionId) && JavaByVersion != null)
            {
                string p;
                if (JavaByVersion.TryGetValue(versionId, out p) && !string.IsNullOrEmpty(p))
                    return p;
            }
            return string.IsNullOrEmpty(JavaPath) ? null : JavaPath;
        }
    }
}