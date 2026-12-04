using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Oxygen.Integrity
{
    /// <summary>一个校验失败（缺失或损坏）的文件。</summary>
    public class IntegrityItem
    {
        public string Path { get; set; }
        public string Url { get; set; }
        public string Sha1 { get; set; }
        public string Kind { get; set; }
        public string Reason { get; set; }

        public string ToText()
        {
            return "[" + Kind + "] " + Path + "  (" + Reason + ")";
        }
    }

    /// <summary>文件完整性校验结果。</summary>
    public class IntegrityReport
    {
        public string VersionId { get; set; }
        public int CheckedFiles { get; set; }
        public int CheckedAssets { get; set; }
        public List<IntegrityItem> Bad { get; set; } = new List<IntegrityItem>();

        public bool Ok { get { return Bad.Count == 0; } }

        public string ToText()
        {
            if (Ok) return "完整性校验通过：已校验 " + CheckedFiles + " 个文件、" + CheckedAssets + " 个资源";
            var sb = new StringBuilder();
            sb.AppendLine("完整性校验发现 " + Bad.Count + " 个问题（已校验 " + CheckedFiles + " 个文件、" + CheckedAssets + " 个资源）:");
            foreach (var item in Bad.Take(50)) sb.AppendLine("  " + item.ToText());
            if (Bad.Count > 50) sb.AppendLine("  …其余 " + (Bad.Count - 50) + " 项省略");
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// 校验 libraries / assets / 客户端 jar 的 SHA1，缺失或损坏可自动重新下载。
    /// 用于安装之后、运行之前以及运行中随时检查（不依赖安装流程）。
    /// </summary>
    public class IntegrityChecker
    {
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public IntegrityChecker(LauncherOptions options, Downloader downloader)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        }

        /// <summary>校验某个已解析版本的全部文件（同步包装）。</summary>
        public IntegrityReport Check(MinecraftVersion version, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            return CheckAsync(version, progress, ct).GetAwaiter().GetResult();
        }

        /// <summary>校验某个已解析版本的全部文件（libraries / natives / assets / 客户端 jar / 日志配置）。</summary>
        public async Task<IntegrityReport> CheckAsync(MinecraftVersion version, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            if (version == null) throw new ArgumentNullException(nameof(version));
            var report = new IntegrityReport { VersionId = version.Id };

            // 1. 客户端 jar
            var client = version.Downloads?.Client;
            if (client != null && !string.IsNullOrEmpty(client.Sha1))
            {
                var jarPath = _options.ClientJarPath(version.Id);
                report.CheckedFiles++;
                Verify(report, jarPath, client.Url, client.Sha1, "客户端", "客户端 jar");
            }

            // 2. 日志配置
            if (version.Logging?.Client?.File != null)
            {
                var lf = version.Logging.Client.File;
                var logPath = Path.Combine(_options.AssetsDir, "log_configs", lf.Id);
                report.CheckedFiles++;
                Verify(report, logPath, lf.Url, lf.Sha1, "日志配置", "日志配置");
            }

            // 3. 资源索引
            var assetIndex = version.AssetIndex;
            string indexPath = null;
            if (assetIndex != null && !string.IsNullOrEmpty(assetIndex.Id))
            {
                indexPath = Path.Combine(_options.AssetsDir, "indexes", assetIndex.Id + ".json");
                report.CheckedFiles++;
                Verify(report, indexPath, assetIndex.Url, assetIndex.Sha1, "资源索引", "资源索引 " + assetIndex.Id);
            }

            // 4. 库与原生库
            foreach (var lib in version.Libraries ?? new List<Library>())
            {
                if (!RuleEvaluator.Allows(lib.Rules)) continue;

                var artifact = lib.Downloads?.Artifact;
                bool isNativeOnly = lib.Natives != null && lib.Natives.Count > 0;
                if (artifact == null && !isNativeOnly)
                {
                    artifact = new Artifact { Path = DerivePath(lib.Name), Url = BuildLibraryUrl(lib, null) };
                }
                if (artifact != null && !string.IsNullOrEmpty(artifact.Sha1))
                {
                    report.CheckedFiles++;
                    Verify(report, ResolveArtifactPath(artifact), artifact.Url, artifact.Sha1, "库", lib.Name);
                }

                if (isNativeOnly)
                {
                    var os = Util.OsName();
                    var classifierKey = lib.Natives.ContainsKey(os) ? lib.Natives[os] : null;
                    if (classifierKey == null && os == "osx") classifierKey = lib.Natives.ContainsKey("macos") ? lib.Natives["macos"] : null;
                    if (classifierKey != null)
                    {
                        classifierKey = classifierKey.Replace("${arch}", Util.OsArch());
                        var nativeArtifact = lib.Downloads?.Classifiers != null && lib.Downloads.Classifiers.ContainsKey(classifierKey)
                            ? lib.Downloads.Classifiers[classifierKey]
                            : null;
                        if (nativeArtifact == null)
                            nativeArtifact = new Artifact { Path = DerivePath(lib.Name, classifierKey), Url = BuildLibraryUrl(lib, classifierKey) };
                        if (!string.IsNullOrEmpty(nativeArtifact.Sha1))
                        {
                            report.CheckedFiles++;
                            Verify(report, ResolveArtifactPath(nativeArtifact), nativeArtifact.Url, nativeArtifact.Sha1,
                                "原生库", lib.Name + " (" + classifierKey + ")");
                        }
                    }
                }
            }

            // 5. 资源对象（逐个校验 SHA1）
            if (indexPath != null && File.Exists(indexPath))
            {
                try
                {
                    var index = JsonConvert.DeserializeObject<AssetIndex>(File.ReadAllText(indexPath));
                    if (index?.Objects != null)
                    {
                        foreach (var kv in index.Objects)
                        {
                            ct.ThrowIfCancellationRequested();
                            var obj = kv.Value;
                            if (obj == null || string.IsNullOrEmpty(obj.Hash)) continue;
                            var rel = obj.Hash.Substring(0, 2) + "/" + obj.Hash;
                            var dest = Path.Combine(_options.AssetsDir, "objects", rel.Replace('/', Path.DirectorySeparatorChar));
                            var url = "https://resources.download.minecraft.net/" + rel;
                            report.CheckedAssets++;
                            Verify(report, dest, url, obj.Hash, "资源", kv.Key, false);
                            if (report.CheckedAssets % 200 == 0)
                                progress?.Report("已校验资源 " + report.CheckedAssets + " 个");
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    report.Bad.Add(new IntegrityItem
                    {
                        Kind = "资源索引",
                        Path = indexPath,
                        Reason = "无法解析资源索引: " + ex.Message
                    });
                }
            }

            progress?.Report(report.ToText());
            return report;
        }

        /// <summary>修复校验报告中的问题文件（未提供报告时先执行校验）。</summary>
        public async Task<IntegrityReport> RepairAsync(MinecraftVersion version, IntegrityReport report = null,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            if (version == null) throw new ArgumentNullException(nameof(version));
            if (report == null) report = await CheckAsync(version, progress, ct).ConfigureAwait(false);
            if (report.Ok) return report;

            var repaired = new List<IntegrityItem>();
            foreach (var item in report.Bad.ToList())
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(item.Url) || string.IsNullOrEmpty(item.Sha1))
                {
                    progress?.Report("无法自动修复（缺少下载地址或哈希）: " + item.Path);
                    continue;
                }

                try
                {
                    progress?.Report("重新下载 " + item.Kind + ": " + Path.GetFileName(item.Path));
                    await _downloader.DownloadAsync(item.Url, item.Path, item.Sha1, ct).ConfigureAwait(false);
                    repaired.Add(item);
                    report.Bad.Remove(item);
                }
                catch (Exception ex)
                {
                    progress?.Report("修复失败 " + Path.GetFileName(item.Path) + ": " + ex.Message);
                }
            }

            progress?.Report("修复完成，成功 " + repaired.Count + " 个，剩余 " + report.Bad.Count + " 个问题");
            return report;
        }

        private void Verify(IntegrityReport report, string path, string url, string sha1, string kind, string display, bool hashAlways = true)
        {
            if (string.IsNullOrEmpty(sha1)) return;
            if (!File.Exists(path))
            {
                report.Bad.Add(new IntegrityItem
                {
                    Kind = kind,
                    Path = path,
                    Url = url,
                    Sha1 = sha1,
                    Reason = "文件缺失"
                });
                return;
            }

            try
            {
                var actual = Util.ComputeSha1(path);
                if (!string.Equals(actual, sha1, StringComparison.OrdinalIgnoreCase))
                {
                    report.Bad.Add(new IntegrityItem
                    {
                        Kind = kind,
                        Path = path,
                        Url = url,
                        Sha1 = sha1,
                        Reason = "SHA1 不匹配（实际 " + actual + "）"
                    });
                }
            }
            catch (Exception ex)
            {
                report.Bad.Add(new IntegrityItem
                {
                    Kind = kind,
                    Path = path,
                    Url = url,
                    Sha1 = sha1,
                    Reason = "无法读取: " + ex.Message
                });
            }
        }

        private string ResolveArtifactPath(Artifact artifact)
        {
            var rel = artifact.Path;
            return Path.Combine(_options.LibrariesDir, (rel ?? "").Replace('/', Path.DirectorySeparatorChar));
        }

        private static string DerivePath(string name, string classifier = null)
        {
            if (MavenArtifact.TryParse(name, out var a))
            {
                var old = a.Classifier;
                if (!string.IsNullOrEmpty(classifier)) a.Classifier = classifier;
                var p = a.BasePath();
                a.Classifier = old;
                return p;
            }
            return name;
        }

        private static string BuildLibraryUrl(Library lib, string classifier)
        {
            if (!MavenArtifact.TryParse(lib.Name, out var a)) return null;
            if (!string.IsNullOrEmpty(classifier)) a.Classifier = classifier;
            var baseUrl = lib.Url;
            if (string.IsNullOrEmpty(baseUrl)) baseUrl = "https://libraries.minecraft.net/";
            if (!baseUrl.EndsWith("/")) baseUrl += "/";
            return baseUrl + a.BasePath();
        }
    }
}