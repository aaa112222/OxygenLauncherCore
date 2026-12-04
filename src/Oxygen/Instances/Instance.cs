using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace Oxygen
{
    /// <summary>
    /// 实例配置（每个实例独立的 Java 路径、JVM 参数、环境变量与游戏目录）。
    /// 序列化到 &lt;mc&gt;/Oxygen/instances/&lt;id&gt;/instance.json。
    /// </summary>
    public class InstanceConfig
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("versionId")] public string VersionId { get; set; }

        /// <summary>加载器类型：vanilla / fabric / forge / quilt / neoforge。</summary>
        [JsonProperty("loader")] public string Loader { get; set; } = "vanilla";

        /// <summary>加载器版本（forge 完整版本号或 fabric loader 版本）。</summary>
        [JsonProperty("loaderVersion")] public string LoaderVersion { get; set; }

        /// <summary>实例专属 Java 可执行文件路径；为空则自动探测。</summary>
        [JsonProperty("javaPath")] public string JavaPath { get; set; }

        /// <summary>实例专属 JVM 参数（空格分隔，支持引号分组）。</summary>
        [JsonProperty("jvmArgs")] public string JvmArgs { get; set; }

        /// <summary>实例专属游戏参数。</summary>
        [JsonProperty("gameArgs")] public string GameArgs { get; set; }

        [JsonProperty("minMemoryMb")] public int MinMemoryMb { get; set; }
        [JsonProperty("maxMemoryMb")] public int MaxMemoryMb { get; set; }
        [JsonProperty("width")] public int? Width { get; set; }
        [JsonProperty("height")] public int? Height { get; set; }

        /// <summary>实例专属环境变量（写入游戏进程）。</summary>
        [JsonProperty("environment")] public Dictionary<string, string> Environment { get; set; }

        /// <summary>是否把实例目录作为游戏目录（版本隔离）；false 则与其他实例共用版本默认目录。</summary>
        [JsonProperty("isolate")] public bool Isolate { get; set; } = true;

        /// <summary>启动前 Mod 预校验：off / warn / block。</summary>
        [JsonProperty("preflight")] public string Preflight { get; set; } = "warn";

        /// <summary>启动前校验 libraries / assets / 客户端 jar 的 SHA1（版本独立设置）。</summary>
        [JsonProperty("integrityCheck")] public bool IntegrityCheck { get; set; }

        /// <summary>校验发现缺失或损坏时自动重新下载修复。</summary>
        [JsonProperty("integrityRepair")] public bool IntegrityRepair { get; set; } = true;

        /// <summary>启动前检查 Mod 更新（仅提示，不自动更新）。</summary>
        [JsonProperty("modUpdateCheck")] public bool ModUpdateCheck { get; set; } = true;

        /// <summary>启动前自动补全缺失的必需前置 Mod。</summary>
        [JsonProperty("autoInstallDependencies")] public bool AutoInstallDependencies { get; set; } = true;

        [JsonProperty("icon")] public string Icon { get; set; }
        [JsonProperty("notes")] public string Notes { get; set; }
        [JsonProperty("createdAt")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        [JsonProperty("lastPlayed")] public DateTime? LastPlayed { get; set; }

        public ModPreflightMode PreflightMode
        {
            get
            {
                switch ((Preflight ?? "warn").Trim().ToLowerInvariant())
                {
                    case "off": return ModPreflightMode.Off;
                    case "block": return ModPreflightMode.Block;
                    default: return ModPreflightMode.Warn;
                }
            }
        }

        /// <summary>从 instance.json 读取配置；文件缺失或内容非法时返回 null。</summary>
        public static InstanceConfig Load(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var cfg = JsonConvert.DeserializeObject<InstanceConfig>(File.ReadAllText(path, Encoding.UTF8));
                if (cfg == null) return null;
                if (cfg.Environment == null) cfg.Environment = new Dictionary<string, string>();
                return cfg;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// 一个游戏实例：拥有独立目录、独立配置、独立 Mod 集合。
    /// 目录结构：&lt;mc&gt;/Oxygen/instances/&lt;id&gt;/{instance.json, mods/, config/, saves/, logs/, resourcepacks/}
    /// </summary>
    public class Instance
    {
        public const string ConfigFileName = "instance.json";

        public string Id { get; private set; }
        public string Directory { get; private set; }
        public InstanceConfig Config { get; private set; }

        private Instance(string id, string directory, InstanceConfig config)
        {
            Id = id;
            Directory = directory;
            Config = config;
        }

        public string Name
        {
            get { return string.IsNullOrWhiteSpace(Config.Name) ? Id : Config.Name; }
        }

        public string ModsDir { get { return Path.Combine(Directory, "mods"); } }
        public string ConfigDir { get { return Path.Combine(Directory, "config"); } }
        public string SavesDir { get { return Path.Combine(Directory, "saves"); } }
        public string LogsDir { get { return Path.Combine(Directory, "logs"); } }
        public string ResourcePacksDir { get { return Path.Combine(Directory, "resourcepacks"); } }
        public string ConfigPath { get { return Path.Combine(Directory, ConfigFileName); } }

        internal static Instance FromDirectory(string dir)
        {
            var path = Path.Combine(dir, ConfigFileName);
            if (!File.Exists(path)) return null;
            var cfg = JsonConvert.DeserializeObject<InstanceConfig>(File.ReadAllText(path, Encoding.UTF8));
            if (cfg == null) return null;
            if (cfg.Environment == null) cfg.Environment = new Dictionary<string, string>();
            return new Instance(Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)), dir, cfg);
        }

        internal static Instance CreateNew(string id, string dir, InstanceConfig cfg)
        {
            var inst = new Instance(id, dir, cfg);
            inst.EnsureDirectories();
            inst.Save();
            return inst;
        }

        public void EnsureDirectories()
        {
            Util.EnsureDirectory(Directory);
            Util.EnsureDirectory(ModsDir);
            Util.EnsureDirectory(ConfigDir);
            Util.EnsureDirectory(SavesDir);
            Util.EnsureDirectory(LogsDir);
            Util.EnsureDirectory(ResourcePacksDir);
        }

        public void Save()
        {
            Util.EnsureDirectory(Directory);
            File.WriteAllText(ConfigPath,
                JsonConvert.SerializeObject(Config, Formatting.Indented),
                new UTF8Encoding(false));
        }

        public void Rename(string newName)
        {
            Config.Name = string.IsNullOrWhiteSpace(newName) ? Config.Name : newName.Trim();
            Save();
        }

        /// <summary>转换为启动设置（账号字段由调用方填充）。</summary>
        public LaunchSettings ToLaunchSettings(LauncherOptions options)
        {
            var gameDir = Config.Isolate ? Directory : options.GameDir(Config.VersionId);
            return new LaunchSettings
            {
                VersionId = Config.VersionId,
                GameDirectory = gameDir,
                JavaExecutable = string.IsNullOrWhiteSpace(Config.JavaPath) ? null : Config.JavaPath,
                MinMemoryMb = Config.MinMemoryMb,
                MaxMemoryMb = Config.MaxMemoryMb,
                Width = Config.Width,
                Height = Config.Height,
                ExtraJvmArgs = Config.JvmArgs,
                ExtraGameArgs = Config.GameArgs,
                Environment = Config.Environment,
                InstanceId = Id,
                PreflightMode = Config.PreflightMode
            };
        }

        /// <summary>该实例实际生效的 Mod 目录（未隔离时为版本默认目录下的 mods）。</summary>
        public string EffectiveModsDir(LauncherOptions options)
        {
            return Config.Isolate ? ModsDir : Path.Combine(options.GameDir(Config.VersionId), "mods");
        }

        public void MarkPlayed()
        {
            Config.LastPlayed = DateTime.UtcNow;
            Save();
        }
    }
}