using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Oxygen.Bedrock
{
    /// <summary>基岩版包形态：旧 UWP 商店包 / 新 GDK 包 / 解包隔离版。</summary>
    public enum BedrockPackageKind
    {
        Unknown,
        Uwp,
        Gdk,
        Isolated
    }

    /// <summary>系统里检测到的基岩版 Appx 包（商店版）。</summary>
    public class BedrockPackageInfo
    {
        public string Name { get; set; }
        public string PackageFamilyName { get; set; }
        public string AppUserModelId { get; set; }
        public string Version { get; set; }
        public string Architecture { get; set; }
        public string InstallLocation { get; set; }
        public string SignatureKind { get; set; }
        public bool IsDevelopment { get; set; }
        public BedrockPackageKind Kind { get; set; }

        /// <summary>商店包可以直接用 Windows App Activation 激活。</summary>
        public bool CanActivate => Kind == BedrockPackageKind.Uwp || Kind == BedrockPackageKind.Gdk;

        public string ToText()
        {
            return Version + "  " + Kind + "  " + Name + "  " + InstallLocation;
        }
    }

    /// <summary>一个基岩版版本条目（来自官方清单或商店导入）。</summary>
    public class BedrockVersion
    {
        /// <summary>清单中的唯一标识（通常是 uuid）。</summary>
        public string Id { get; set; }

        /// <summary>版本号，如 1.21.50.07。</summary>
        public string Version { get; set; }

        /// <summary>release / beta / preview / store。</summary>
        public string Type { get; set; } = "release";

        /// <summary>直接下载地址（清单提供时可用）；商店版导入时为安装包目录。</summary>
        public string DownloadUrl { get; set; }

        public string Sha256 { get; set; }

        /// <summary>是否来自商店安装包导入（启动时用 UWP 激活）。</summary>
        public bool FromStore { get; set; }

        /// <summary>商店版安装目录（FromStore 时有效）。</summary>
        public string InstallDirectory { get; set; }

        /// <summary>包形态：uwp / gdk / isolated；启动时据此选择激活方式。</summary>
        public string PackageKind { get; set; }

        /// <summary>UWP 激活用的 AppUserModelId（商店版有效，如 Microsoft.MinecraftUWP_8wekyb3d8bbwe!App）。</summary>
        public string AppUserModelId { get; set; }

        /// <summary>是否为 Beta/Preview 等开发通道版本。</summary>
        public bool IsDevelopment { get; set; }

        /// <summary>隔离版专属数据目录（mods/config 保存在这里，与商店版互不干扰）。</summary>
        public string DataDirectory { get; set; }

        public BedrockPackageKind Kind
        {
            get
            {
                if (FromStore)
                    return string.Equals(PackageKind, "gdk", StringComparison.OrdinalIgnoreCase)
                        ? BedrockPackageKind.Gdk
                        : BedrockPackageKind.Uwp;
                return BedrockPackageKind.Isolated;
            }
        }

        public override string ToString()
        {
            return Version + " (" + Type + ")";
        }
    }

    /// <summary>基岩版加载器类型。</summary>
    public enum BedrockLoaderKind
    {
        None,
        /// <summary>LeviLamina：通过 lip 包管理器部署。</summary>
        LeviLamina,
        /// <summary>BLoader：解包部署到游戏目录。</summary>
        BLoader
    }

    /// <summary>加载器部署选项。</summary>
    public class BedrockLoaderOptions
    {
        public BedrockLoaderKind Kind { get; set; } = BedrockLoaderKind.None;

        /// <summary>LeviLamina 版本（如 0.13.5）；为空表示 lip 的 latest。</summary>
        public string Version { get; set; }

        /// <summary>是否允许联网下载部署工具（lip / BLoader 包）。</summary>
        public bool AllowNetwork { get; set; } = true;

        /// <summary>lip 下载地址覆盖（为空使用内置候选）。</summary>
        public string LipUrl { get; set; }

        /// <summary>BLoader 安装包地址（zip）；BLoader 场景必填。</summary>
        public string BLoaderUrl { get; set; }

        /// <summary>是否保留用户 mods / config（默认保留，回滚时也不删除）。</summary>
        public bool KeepUserData { get; set; } = true;
    }

    /// <summary>加载器部署结果。</summary>
    public class BedrockLoaderResult
    {
        public BedrockLoaderKind Kind { get; set; }
        public bool Deployed { get; set; }
        public string Message { get; set; }
        public string BackupDirectory { get; set; }
        public string LaunchExecutable { get; set; }
        public List<string> ChangedFiles { get; set; } = new List<string>();

        public string ToText()
        {
            return (Deployed ? "已部署 " : "未部署 ") + Kind + "：" + Message;
        }
    }

    /// <summary>基岩版版本清单。</summary>
    public class BedrockVersionManifest
    {
        public List<BedrockVersion> Versions { get; set; } = new List<BedrockVersion>();
        public string LatestRelease { get; set; }
        public string LatestPreview { get; set; }

        /// <summary>
        /// 兼容多种清单格式：
        /// {"version":"1.21.x"} / {"versions":[{"uuid","version","type","url"}]} /
        /// {"latest":{"release":"...","preview":"..."},"versions":[...]}
        /// </summary>
        public static BedrockVersionManifest Parse(string json)
        {
            var manifest = new BedrockVersionManifest();
            var root = JObject.Parse(json);

            var latest = root["latest"] as JObject;
            if (latest != null)
            {
                manifest.LatestRelease = (string)latest["release"];
                manifest.LatestPreview = (string)latest["preview"] ?? (string)latest["beta"];
            }

            var arr = root["versions"] as JArray;
            if (arr != null)
            {
                foreach (var item in arr)
                {
                    var v = ParseVersion(item as JObject);
                    if (v != null) manifest.Versions.Add(v);
                }
            }
            else
            {
                var single = ParseVersion(root);
                if (single != null) manifest.Versions.Add(single);
            }

            if (manifest.LatestRelease == null && manifest.Versions.Count > 0)
                manifest.LatestRelease = manifest.Versions[0].Version;
            return manifest;
        }

        private static BedrockVersion ParseVersion(JObject node)
        {
            if (node == null) return null;
            var version = (string)node["version"] ?? (string)node["name"];
            if (string.IsNullOrEmpty(version)) return null;

            return new BedrockVersion
            {
                Id = (string)node["uuid"] ?? (string)node["id"] ?? version,
                Version = version,
                Type = ((string)node["type"] ?? "release").ToLowerInvariant(),
                DownloadUrl = (string)node["url"] ?? (string)node["downloadUrl"],
                Sha256 = (string)node["sha256"] ?? (string)node["sha1"]
            };
        }
    }

    /// <summary>基岩版登录凭据（Xbox Live + 多人游戏认证链）。</summary>
    public class BedrockCredentials
    {
        public string Xuid { get; set; }
        public string UserHash { get; set; }
        public string XstsToken { get; set; }

        /// <summary>EC P-384 公钥（Base64 DER SubjectPublicKeyInfo）。</summary>
        public string IdentityPublicKey { get; set; }

        /// <summary>多人游戏认证服务返回的证书链（JSON 原文）。</summary>
        public string ChainJson { get; set; }

        public DateTime ExpiresAtUtc { get; set; }

        public string ToText()
        {
            return "XUID " + (Xuid ?? "?") + "，凭据有效期至 " + ExpiresAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }
    }

    /// <summary>基岩版启动计划。</summary>
    public class BedrockLaunchPlan
    {
        public string Executable { get; set; }
        public List<string> Arguments { get; set; } = new List<string>();
        public string WorkingDirectory { get; set; }
        public Dictionary<string, string> Environment { get; set; }

        /// <summary>是否通过 UWP（shell:AppsFolder）激活商店版。</summary>
        public bool UseUwpActivation { get; set; }
        public string AppUserModelId { get; set; }

        public string ToCommandLine()
        {
            if (UseUwpActivation)
                return "explorer.exe shell:AppsFolder\\" + AppUserModelId;
            var parts = new List<string> { Executable };
            foreach (var a in Arguments)
                parts.Add(a.IndexOf(' ') >= 0 ? "\"" + a + "\"" : a);
            return string.Join(" ", parts);
        }
    }

    /// <summary>基岩版崩溃/日志诊断结果。</summary>
    public class BedrockDiagnosis
    {
        public bool Crashed { get; set; }
        public string Summary { get; set; }
        public List<BedrockIssue> Issues { get; set; } = new List<BedrockIssue>();
        public string LogPath { get; set; }

        public string ToText()
        {
            var lines = new List<string>();
            lines.Add(Summary ?? (Crashed ? "检测到异常退出" : "未检测到明显异常"));
            foreach (var issue in Issues)
                lines.Add("[" + issue.Kind + "] " + issue.Message);
            return string.Join(Environment.NewLine, lines);
        }
    }

    public class BedrockIssue
    {
        public string Kind { get; set; }
        public string Message { get; set; }
        public string Solution { get; set; }
        public string Sample { get; set; }
    }
}