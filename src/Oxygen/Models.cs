using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Oxygen
{
    /// <summary>顶层版本清单（version_manifest_v2.json）。</summary>
    public class VersionManifest
    {
        [JsonProperty("latest")] public VersionManifestLatest Latest { get; set; }
        [JsonProperty("versions")] public List<VersionManifestEntry> Versions { get; set; }
    }

    public class VersionManifestLatest
    {
        [JsonProperty("release")] public string Release { get; set; }
        [JsonProperty("snapshot")] public string Snapshot { get; set; }
    }

    public class VersionManifestEntry
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("type")] public string Type { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
        [JsonProperty("sha1")] public string Sha1 { get; set; }
        [JsonProperty("time")] public string Time { get; set; }
        [JsonProperty("releaseTime")] public string ReleaseTime { get; set; }
    }

    /// <summary>单个 Minecraft 版本 JSON。</summary>
    public class MinecraftVersion
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("inheritsFrom")] public string InheritsFrom { get; set; }
        [JsonProperty("mainClass")] public string MainClass { get; set; }
        [JsonProperty("minecraftArguments")] public string MinecraftArguments { get; set; }
        [JsonProperty("arguments")] public VersionArguments Arguments { get; set; }
        [JsonProperty("assets")] public string Assets { get; set; }
        [JsonProperty("assetIndex")] public AssetIndexInfo AssetIndex { get; set; }
        [JsonProperty("downloads")] public VersionDownloads Downloads { get; set; }
        [JsonProperty("libraries")] public List<Library> Libraries { get; set; }
        [JsonProperty("javaVersion")] public JavaVersionInfo JavaVersion { get; set; }
        [JsonProperty("logging")] public LoggingConfig Logging { get; set; }
        [JsonProperty("type")] public string Type { get; set; }
        [JsonProperty("releaseTime")] public string ReleaseTime { get; set; }
        [JsonProperty("time")] public string Time { get; set; }
        [JsonProperty("minimumLauncherVersion")] public int MinimumLauncherVersion { get; set; }

        // 非序列化字段：用于解析继承链后的附加信息
        [JsonIgnore] public string ClientJarVersionId { get; set; }
    }

    public class VersionArguments
    {
        [JsonProperty("game")] public List<JToken> Game { get; set; }
        [JsonProperty("jvm")] public List<JToken> Jvm { get; set; }
    }

    public class VersionDownloads
    {
        [JsonProperty("client")] public Artifact Client { get; set; }
        [JsonProperty("client_mappings")] public Artifact ClientMappings { get; set; }
        [JsonProperty("server")] public Artifact Server { get; set; }
        [JsonProperty("windows_server")] public Artifact WindowsServer { get; set; }
    }

    public class Artifact
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("path")] public string Path { get; set; }
        [JsonProperty("sha1")] public string Sha1 { get; set; }
        [JsonProperty("size")] public long Size { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
    }

    public class AssetIndexInfo
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("sha1")] public string Sha1 { get; set; }
        [JsonProperty("size")] public long Size { get; set; }
        [JsonProperty("totalSize")] public long TotalSize { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
    }

    public class JavaVersionInfo
    {
        [JsonProperty("component")] public string Component { get; set; }
        [JsonProperty("majorVersion")] public int MajorVersion { get; set; }
    }

    public class LoggingConfig
    {
        [JsonProperty("client")] public LoggingClient Client { get; set; }
    }

    public class LoggingClient
    {
        [JsonProperty("argument")] public string Argument { get; set; }
        [JsonProperty("file")] public Artifact File { get; set; }
        [JsonProperty("type")] public string Type { get; set; }
    }

    public class Library
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("rules")] public List<Rule> Rules { get; set; }
        [JsonProperty("downloads")] public LibraryDownloads Downloads { get; set; }
        [JsonProperty("natives")] public Dictionary<string, string> Natives { get; set; }
        [JsonProperty("extract")] public Extract Extract { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
    }

    public class LibraryDownloads
    {
        [JsonProperty("artifact")] public Artifact Artifact { get; set; }
        [JsonProperty("classifiers")] public Dictionary<string, Artifact> Classifiers { get; set; }
    }

    public class Extract
    {
        [JsonProperty("exclude")] public List<string> Exclude { get; set; }
    }

    public class Rule
    {
        [JsonProperty("action")] public string Action { get; set; }
        [JsonProperty("os")] public OsRule Os { get; set; }
        [JsonProperty("features")] public Dictionary<string, object> Features { get; set; }
    }

    public class OsRule
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("arch")] public string Arch { get; set; }
        [JsonProperty("version")] public string Version { get; set; }
    }

    public class AssetIndex
    {
        [JsonProperty("objects")] public Dictionary<string, AssetObject> Objects { get; set; }
    }

    public class AssetObject
    {
        [JsonProperty("hash")] public string Hash { get; set; }
        [JsonProperty("size")] public long Size { get; set; }
    }

    public class MavenArtifact
    {
        public string Group { get; set; }
        public string Artifact { get; set; }
        public string Version { get; set; }
        public string Classifier { get; set; }

        public static bool TryParse(string name, out MavenArtifact result)
        {
            result = null;
            if (string.IsNullOrEmpty(name)) return false;
            var parts = name.Split(':');
            if (parts.Length < 3) return false;
            result = new MavenArtifact
            {
                Group = parts[0],
                Artifact = parts[1],
                Version = parts[2],
                Classifier = parts.Length >= 4 ? parts[3] : null
            };
            return true;
        }

        public string BasePath(string extension = "jar")
        {
            var p = Group.Replace('.', '/') + "/" + Artifact + "/" + Version + "/" + Artifact + "-" + Version;
            if (!string.IsNullOrEmpty(Classifier)) p += "-" + Classifier;
            return p + "." + extension;
        }
    }
}