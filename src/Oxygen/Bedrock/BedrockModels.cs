using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Oxygen.Bedrock
{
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

        public override string ToString()
        {
            return Version + " (" + Type + ")";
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