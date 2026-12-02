using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Oxygen
{
    /// <summary>负责下载/解析版本 JSON 并处理 inheritsFrom 继承链。</summary>
    public class VersionResolver
    {
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public VersionResolver(LauncherOptions options, Downloader downloader)
        {
            _options = options;
            _downloader = downloader;
        }

        public async Task<VersionManifest> GetManifestAsync(CancellationToken ct = default(CancellationToken))
        {
            var json = await _downloader.GetStringAsync(_options.VersionManifestUrl, ct).ConfigureAwait(false);
            return JsonConvert.DeserializeObject<VersionManifest>(json);
        }

        public async Task<VersionManifestEntry> FindVersionAsync(string id, CancellationToken ct = default(CancellationToken))
        {
            var manifest = await GetManifestAsync(ct).ConfigureAwait(false);
            return manifest.Versions?.FirstOrDefault(v => string.Equals(v.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>获取并合并版本（含继承）。结果写入本地 versions 目录缓存。</summary>
        public async Task<MinecraftVersion> ResolveAsync(string id, bool saveToDisk, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            return await ResolveRecursiveAsync(id, saveToDisk, progress, new HashSet<string>(), ct).ConfigureAwait(false);
        }

        private async Task<MinecraftVersion> ResolveRecursiveAsync(string id, bool saveToDisk, IProgress<string> progress, HashSet<string> stack, CancellationToken ct)
        {
            if (stack.Contains(id))
                throw new InvalidOperationException("版本继承循环: " + string.Join(" -> ", stack) + " -> " + id);
            stack.Add(id);

            var jsonPath = _options.VersionJsonPath(id);
            MinecraftVersion v;

            if (File.Exists(jsonPath))
            {
                v = JsonConvert.DeserializeObject<MinecraftVersion>(File.ReadAllText(jsonPath));
            }
            else
            {
                progress?.Report("解析版本 " + id);
                var entry = await FindVersionAsync(id, ct).ConfigureAwait(false);
                if (entry == null) throw new InvalidOperationException("未知版本: " + id);
                var json = await _downloader.GetStringAsync(entry.Url, ct).ConfigureAwait(false);
                v = JsonConvert.DeserializeObject<MinecraftVersion>(json);
                if (saveToDisk)
                {
                    Util.EnsureDirectory(_options.VersionDir(id));
                    File.WriteAllText(jsonPath, json);
                }
            }

            if (!string.IsNullOrEmpty(v.InheritsFrom))
            {
                var parent = await ResolveRecursiveAsync(v.InheritsFrom, saveToDisk, progress, stack, ct).ConfigureAwait(false);
                v = Merge(parent, v);
            }

            v.Id = id;
            if (v.ClientJarVersionId == null) v.ClientJarVersionId = id;
            stack.Remove(id);
            return v;
        }

        private static MinecraftVersion Merge(MinecraftVersion parent, MinecraftVersion child)
        {
            var merged = new MinecraftVersion
            {
                Id = child.Id,
                InheritsFrom = null,
                MainClass = child.MainClass ?? parent.MainClass,
                MinecraftArguments = child.MinecraftArguments ?? parent.MinecraftArguments,
                Assets = child.Assets ?? parent.Assets,
                AssetIndex = child.AssetIndex ?? parent.AssetIndex,
                Downloads = child.Downloads ?? parent.Downloads,
                JavaVersion = child.JavaVersion ?? parent.JavaVersion,
                Logging = child.Logging ?? parent.Logging,
                Type = child.Type ?? parent.Type,
                Time = child.Time ?? parent.Time,
                ReleaseTime = child.ReleaseTime ?? parent.ReleaseTime,
                MinimumLauncherVersion = Math.Max(child.MinimumLauncherVersion, parent.MinimumLauncherVersion)
            };

            // 客户端 jar：优先子版本，否则用父版本（记录其所属版本 id）
            if (child.Downloads?.Client != null)
                merged.ClientJarVersionId = child.Id;
            else if (parent.Downloads?.Client != null)
                merged.ClientJarVersionId = parent.ClientJarVersionId ?? parent.Id;

            merged.Arguments = MergeArguments(parent.Arguments, child.Arguments);
            merged.Libraries = MergeLibraries(parent.Libraries, child.Libraries);
            return merged;
        }

        private static VersionArguments MergeArguments(VersionArguments parent, VersionArguments child)
        {
            var args = new VersionArguments { Game = new List<JToken>(), Jvm = new List<JToken>() };
            if (parent != null)
            {
                args.Game.AddRange(parent.Game ?? new List<JToken>());
                args.Jvm.AddRange(parent.Jvm ?? new List<JToken>());
            }
            if (child != null)
            {
                args.Game.AddRange(child.Game ?? new List<JToken>());
                args.Jvm.AddRange(child.Jvm ?? new List<JToken>());
            }
            return args;
        }

        private static List<Library> MergeLibraries(List<Library> parent, List<Library> child)
        {
            var map = new Dictionary<string, Library>();
            if (parent != null)
                foreach (var l in parent) { var k = LibKey(l); if (k != null) map[k] = l; }
            if (child != null)
                foreach (var l in child) { var k = LibKey(l); if (k != null) map[k] = l; }
            return map.Values.ToList();
        }

        /// <summary>
        /// 库去重键：按 group:artifact(:classifier) + 原生标记 + 平台限定归并。
        /// 版本号不参与比较，使子版本能覆盖父版本（如 Fabric 用新版 ASM 替换原版 ASM）；
        /// 但带 os 限定的条目必须按平台区分，否则会把不同平台专用的同名库（如 1.12.2 的
        /// lwjgl 2.9.4 与 2.9.2）误合并，导致本平台库丢失。
        /// </summary>
        private static string LibKey(Library l)
        {
            if (string.IsNullOrEmpty(l.Name)) return null;
            var native = l.Natives != null && l.Natives.Count > 0;
            string baseKey;
            MavenArtifact a;
            if (MavenArtifact.TryParse(l.Name, out a))
            {
                baseKey = a.Group + ":" + a.Artifact;
                if (!string.IsNullOrEmpty(a.Classifier)) baseKey += ":" + a.Classifier;
            }
            else
            {
                baseKey = l.Name;
            }
            return baseKey + (native ? ":natives" : ":artifact") + OsFingerprint(l.Rules);
        }

        /// <summary>把 rules 中的操作系统限定压成指纹，无平台限定时为空串（便于版本覆盖）。</summary>
        private static string OsFingerprint(List<Rule> rules)
        {
            if (rules == null || rules.Count == 0) return "";
            var parts = new List<string>();
            var any = false;
            foreach (var r in rules)
            {
                if (r == null || r.Os == null) continue;
                any = true;
                parts.Add((r.Action ?? "") + ":" + (r.Os.Name ?? "") + ":" + (r.Os.Arch ?? "") + ":" + (r.Os.Version ?? ""));
            }
            if (!any) return "";
            parts.Sort(StringComparer.Ordinal);
            return "|" + string.Join(";", parts);
        }
    }
}