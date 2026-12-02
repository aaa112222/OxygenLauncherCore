using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Oxygen
{
    public class InstallResult
    {
        public List<string> ClassPathJars { get; set; } = new List<string>();
        public string NativesDir { get; set; }
        public string ClientJarPath { get; set; }
    }

    /// <summary>安装（下载）游戏本体：客户端 jar、库、原生库、资源索引与资源文件。</summary>
    public class MinecraftInstaller
    {
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public MinecraftInstaller(LauncherOptions options, Downloader downloader)
        {
            _options = options;
            _downloader = downloader;
        }

        public async Task<InstallResult> InstallAsync(MinecraftVersion version, bool downloadAssets, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            var result = new InstallResult();
            var id = version.Id;

            // 1. 客户端 jar
            var client = version.Downloads?.Client;
            if (client != null)
            {
                var clientJarVersionId = id;
                var clientJarPath = _options.ClientJarPath(clientJarVersionId);
                var sourceId = version.ClientJarVersionId ?? id;
                if (sourceId != id && !File.Exists(clientJarPath))
                {
                    var sourceJar = _options.ClientJarPath(sourceId);
                    try
                    {
                        if (File.Exists(sourceJar) && (string.IsNullOrEmpty(client.Sha1) || Util.ComputeSha1(sourceJar) == client.Sha1))
                            File.Copy(sourceJar, clientJarPath, true);
                    }
                    catch { }
                }
                progress?.Report($"下载客户端 {clientJarVersionId}.jar");
                await _downloader.DownloadAsync(client.Url, clientJarPath, client.Sha1, ct).ConfigureAwait(false);
                result.ClientJarPath = clientJarPath;
            }

            // 2. 资源索引 + 资源
            var assetIndex = version.AssetIndex;
            if (assetIndex != null && !string.IsNullOrEmpty(assetIndex.Id))
            {
                var indexPath = Path.Combine(_options.AssetsDir, "indexes", assetIndex.Id + ".json");
                if (!File.Exists(indexPath) || (assetIndex.Sha1 != null && Util.ComputeSha1(indexPath) != assetIndex.Sha1))
                {
                    progress?.Report("下载资源索引 " + assetIndex.Id);
                    await _downloader.DownloadAsync(assetIndex.Url, indexPath, assetIndex.Sha1, ct).ConfigureAwait(false);
                }
                if (downloadAssets)
                {
                    await DownloadAssetsAsync(indexPath, progress, ct).ConfigureAwait(false);
                }
            }

            // 3. 库 + 原生库
            var nativesDir = Path.Combine(_options.VersionDir(id), "natives");
            Util.EnsureDirectory(nativesDir);
            result.NativesDir = nativesDir;

            int total = version.Libraries?.Count ?? 0;
            var libs = version.Libraries ?? new List<Library>();
            var cpJars = new string[libs.Count];
            var nativesToExtract = new List<Tuple<string, Extract>>();
            var gate = new object();
            int downloaded = 0;

            // 库与原生库并行下载（全局并发受 Downloader.MaxParallelFiles 控制）
            using (var sem = new SemaphoreSlim(Math.Max(1, _downloader.MaxParallelFiles)))
            {
                var tasks = new List<Task>();
                for (int idx = 0; idx < libs.Count; idx++)
                {
                    var lib = libs[idx];
                    if (!RuleEvaluator.Allows(lib.Rules)) continue;

                    bool isNativeOnly = lib.Natives != null && lib.Natives.Count > 0;
                    var artifact = lib.Downloads?.Artifact;
                    if (artifact == null && !isNativeOnly)
                    {
                        // fabric/quilt 等只有 name+url，按 name 推导
                        artifact = new Artifact { Path = DerivePath(lib.Name), Url = BuildLibraryUrl(lib, null) };
                    }

                    string jarPath = artifact != null ? ResolveArtifactPath(lib, artifact) : null;
                    string jarUrl = artifact != null ? (artifact.Url ?? BuildLibraryUrl(lib, null)) : null;
                    string jarSha1 = artifact?.Sha1;

                    string nativePath = null;
                    string nativeUrl = null;
                    string nativeSha1 = null;
                    Extract extractRule = null;
                    if (lib.Natives != null && lib.Natives.Count > 0)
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
                            nativePath = ResolveArtifactPath(lib, nativeArtifact);
                            nativeUrl = nativeArtifact.Url ?? BuildLibraryUrl(lib, classifierKey);
                            nativeSha1 = nativeArtifact.Sha1;
                            extractRule = lib.Extract;
                        }
                    }

                    var index = idx;
                    var np = nativePath;
                    var nu = nativeUrl;
                    var ns = nativeSha1;
                    var ne = extractRule;

                    tasks.Add(Task.Run(async () =>
                    {
                        await sem.WaitAsync(ct).ConfigureAwait(false);
                        try
                        {
                            if (jarPath != null)
                            {
                                await _downloader.DownloadAsync(jarUrl, jarPath, jarSha1, ct).ConfigureAwait(false);
                                cpJars[index] = jarPath;
                            }
                            if (np != null)
                            {
                                await _downloader.DownloadAsync(nu, np, ns, ct).ConfigureAwait(false);
                                lock (gate) nativesToExtract.Add(Tuple.Create(np, ne));
                            }

                            int n;
                            lock (gate) n = ++downloaded;
                            if (n % 20 == 0 || n == total)
                                progress?.Report($"库 [{n}/{total}]");
                        }
                        finally { sem.Release(); }
                    }, ct));
                }
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }

            // 原生库解压（串行，避免并发写同一目录）
            foreach (var item in nativesToExtract)
                ExtractNatives(item.Item1, nativesDir, item.Item2);

            result.ClassPathJars.AddRange(cpJars.Where(s => s != null));
            // 4. logging 配置文件
            if (version.Logging?.Client?.File != null)
            {
                var lf = version.Logging.Client.File;
                var logPath = Path.Combine(_options.AssetsDir, "log_configs", lf.Id);
                await _downloader.DownloadAsync(lf.Url, logPath, lf.Sha1, ct).ConfigureAwait(false);
            }

            progress?.Report("安装完成: " + id);
            return result;
        }

        private async Task DownloadAssetsAsync(string indexPath, IProgress<string> progress, CancellationToken ct)
        {
            var index = JsonConvert.DeserializeObject<AssetIndex>(File.ReadAllText(indexPath));
            if (index.Objects == null || index.Objects.Count == 0) return;

            var objects = index.Objects
                .Where(kv => !string.IsNullOrEmpty(kv.Value?.Hash))
                .ToList();

            progress?.Report($"下载资源文件（共 {objects.Count} 个）...");
            int done = 0;
            using (var sem = new SemaphoreSlim(Math.Max(1, _downloader.MaxParallelFiles)))
            {
                var tasks = objects.Select(async kv =>
                {
                    await sem.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        var hash = kv.Value.Hash;
                        var rel = hash.Substring(0, 2) + "/" + hash;
                        var dest = Path.Combine(_options.AssetsDir, "objects", rel);
                        var url = "https://resources.download.minecraft.net/" + rel;
                        if (!File.Exists(dest) || new FileInfo(dest).Length != kv.Value.Size)
                            await _downloader.DownloadAsync(url, dest, hash, ct).ConfigureAwait(false);
                        int n = Interlocked.Increment(ref done);
                        if (n % 200 == 0) progress?.Report($"资源 {n}/{objects.Count}");
                    }
                    finally { sem.Release(); }
                });
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
        }

        private string ResolveArtifactPath(Library lib, Artifact artifact)
        {
            var rel = artifact.Path;
            if (string.IsNullOrEmpty(rel))
            {
                rel = DerivePath(lib.Name);
            }
            return Path.Combine(_options.LibrariesDir, rel.Replace('/', Path.DirectorySeparatorChar));
        }

        private string DerivePath(string name, string classifier = null)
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

        private string BuildLibraryUrl(Library lib, string classifier)
        {
            // 旧版库无显式 url 时，从 name 推导到 maven 地址
            if (!MavenArtifact.TryParse(lib.Name, out var a)) return null;
            if (!string.IsNullOrEmpty(classifier)) a.Classifier = classifier;
            var baseUrl = lib.Url;
            if (string.IsNullOrEmpty(baseUrl)) baseUrl = "https://libraries.minecraft.net/";
            if (!baseUrl.EndsWith("/")) baseUrl += "/";
            var path = a.BasePath();
            return baseUrl + path;
        }

        private static void ExtractNatives(string jarPath, string nativesDir, Extract extract)
        {
            var exclude = extract?.Exclude ?? new List<string>();
            using (var zip = ZipFile.OpenRead(jarPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var entryPath = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    if (entryPath.StartsWith("META-INF")) continue;
                    if (exclude.Any(e => entry.FullName.StartsWith(e, StringComparison.OrdinalIgnoreCase))) continue;
                    var dest = Path.Combine(nativesDir, entryPath);
                    Util.EnsureDirectory(Path.GetDirectoryName(dest));
                    entry.ExtractToFile(dest, true);
                }
            }
        }
    }
}