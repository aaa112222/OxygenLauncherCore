using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Oxygen.Bedrock
{
    /// <summary>
    /// 基岩版版本清单的本地持有者。
    /// 官方没有稳定的公开清单接口，因此核心不再依赖任何逆向地址：
    /// 清单优先从调用方配置的地址刷新，成功后写入 &lt;bedrock&gt;/manifest.json；
    /// 刷新失败时使用本地缓存；缓存也没有时，直接用本机已安装的版本合成清单。
    /// 这样「自己做版本清单」在任何网络环境下都可用，且完全离线也能列出本地版本。
    /// </summary>
    public class BedrockManifestStore
    {
        private readonly string _rootDir;

        public BedrockManifestStore(string rootDir)
        {
            if (string.IsNullOrWhiteSpace(rootDir)) throw new ArgumentException("清单根目录为空", nameof(rootDir));
            _rootDir = rootDir;
        }

        public string ManifestPath => Path.Combine(_rootDir, "manifest.json");

        /// <summary>读取本地清单缓存；不存在或损坏时返回空清单。</summary>
        public BedrockVersionManifest LoadLocal()
        {
            try
            {
                if (!File.Exists(ManifestPath)) return new BedrockVersionManifest();
                var manifest = JsonConvert.DeserializeObject<BedrockVersionManifest>(File.ReadAllText(ManifestPath, Encoding.UTF8));
                return manifest ?? new BedrockVersionManifest();
            }
            catch
            {
                return new BedrockVersionManifest();
            }
        }

        /// <summary>写入本地清单缓存。</summary>
        public void SaveLocal(BedrockVersionManifest manifest)
        {
            if (manifest == null) return;
            try
            {
                Util.EnsureDirectory(_rootDir);
                File.WriteAllText(ManifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented), new UTF8Encoding(false));
            }
            catch
            {
                // 清单缓存写失败不影响主流程
            }
        }

        /// <summary>把本地安装的版本并入清单（同版本同类型不重复）。</summary>
        public void MergeLocal(BedrockVersionManifest manifest, IEnumerable<BedrockVersion> installed)
        {
            if (manifest == null || installed == null) return;
            foreach (var v in installed)
            {
                if (v == null || string.IsNullOrEmpty(v.Version)) continue;
                if (manifest.Versions.Exists(x =>
                        string.Equals(x.Version, v.Version, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(x.Type, v.Type, StringComparison.OrdinalIgnoreCase)))
                    continue;
                manifest.Versions.Add(v);
            }
        }

        /// <summary>记录一个已安装版本到本地清单。</summary>
        public void Upsert(BedrockVersion version)
        {
            if (version == null || string.IsNullOrEmpty(version.Version)) return;
            var manifest = LoadLocal();
            manifest.Versions.RemoveAll(v =>
                string.Equals(v.Version, version.Version, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(v.Type, version.Type, StringComparison.OrdinalIgnoreCase));
            manifest.Versions.Insert(0, version);
            if (string.IsNullOrEmpty(manifest.LatestRelease) || version.Type == "release")
                manifest.LatestRelease = version.Version;
            SaveLocal(manifest);
        }

        /// <summary>从本地清单中移除一个版本记录。</summary>
        public void Remove(string version, string type = null)
        {
            var manifest = LoadLocal();
            manifest.Versions.RemoveAll(v =>
                string.Equals(v.Version, version, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(type) || string.Equals(v.Type, type, StringComparison.OrdinalIgnoreCase)));
            SaveLocal(manifest);
        }

        /// <summary>
        /// 解析清单：远程候选依次尝试 → 本地缓存 → 本机已安装版本。
        /// 永不抛异常（网络问题由调用方根据结果判断）。
        /// </summary>
        public async Task<BedrockVersionManifest> ResolveAsync(List<string> urls, Downloader downloader,
            IEnumerable<BedrockVersion> installed = null, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            if (urls != null && downloader != null)
            {
                foreach (var url in urls)
                {
                    if (string.IsNullOrWhiteSpace(url)) continue;
                    progress?.Report("刷新基岩版版本清单: " + url);
                    try
                    {
                        string json;
                        var localPath = url.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
                            ? new Uri(url).LocalPath
                            : url;
                        if (File.Exists(localPath))
                        {
                            json = File.ReadAllText(localPath, Encoding.UTF8);
                        }
                        else
                        {
                            json = await downloader.GetStringAsync(url, ct).ConfigureAwait(false);
                        }
                        var remote = BedrockVersionManifest.Parse(json);
                        if (remote.Versions.Count == 0) continue;
                        MergeLocal(remote, installed);
                        SaveLocal(remote);
                        return remote;
                    }
                    catch
                    {
                        // 换下一个候选地址
                    }
                }
            }

            var local = LoadLocal();
            if (local.Versions.Count == 0)
            {
                progress?.Report("使用核心内置清单（离线可用）");
                local = BedrockManifestDefaults.ParseBuiltin();
            }
            MergeLocal(local, installed);
            return local;
        }
    }
}