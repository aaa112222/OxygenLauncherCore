using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Oxygen.Bedrock
{
    /// <summary>
    /// 基岩版版本清单解析与版本安装，三种来源：
    /// - 隔离版：从清单或直链下载安装包，解压到 &lt;bedrock&gt;/versions/&lt;version&gt;，与商店版完全隔离；
    /// - 本地安装包：把 .appx / .msix / .msixbundle / .zip 解压成隔离版（没有微软商店也能用）；
    /// - 商店版导入：登记已安装的商店版目录（只记录路径，不复制文件）。
    /// </summary>
    public class BedrockVersionProvider
    {
        /// <summary>
        /// 内置清单候选地址：由核心维护（本仓库的 bedrock-manifest.json），用户不需要配置。
        /// 拉取失败时自动降级到本地缓存与核心内置清单，再合并本机已装版本。
        /// </summary>
        public static readonly string[] DefaultManifestUrls = BedrockManifestDefaults.RemoteManifestUrls;

        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public BedrockVersionProvider(LauncherOptions options, Downloader downloader)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
            Store = new BedrockManifestStore(RootDir);
        }

        /// <summary>本地清单持有者（远程刷新 → 本地缓存 → 本机已装版本）。</summary>
        public BedrockManifestStore Store { get; }

        /// <summary>按优先级返回清单地址：选项 → 配置文件；为空时完全依赖本地清单。</summary>
        public List<string> ManifestUrls
        {
            get
            {
                var list = new List<string>();
                if (!string.IsNullOrWhiteSpace(_options.BedrockManifestUrl)) list.Add(_options.BedrockManifestUrl);
                if (_options.Config != null && !string.IsNullOrWhiteSpace(_options.Config.BedrockManifestUrl))
                    list.Add(_options.Config.BedrockManifestUrl);
                list.AddRange(DefaultManifestUrls);
                return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        public string ManifestUrl => ManifestUrls.FirstOrDefault();

        public string RootDir
        {
            get
            {
                var dir = _options.BedrockDirectory;
                if (string.IsNullOrWhiteSpace(dir) && _options.Config != null) dir = _options.Config.BedrockDirectory;
                if (string.IsNullOrWhiteSpace(dir))
                    dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Oxygen", "bedrock");
                return dir;
            }
        }

        public string VersionsDir => Path.Combine(RootDir, "versions");
        public string InstancesDir => Path.Combine(RootDir, "instances");
        public string ImportedDir => Path.Combine(RootDir, "imported");
        public string CacheDir => Path.Combine(RootDir, "cache");

        /// <summary>
        /// 获取版本清单：远程候选（可配）→ 本地清单缓存 → 本机已安装版本合成。
        /// 不会因为网络问题直接失败，离线时也能列出本地版本。
        /// </summary>
        public Task<BedrockVersionManifest> GetManifestAsync(IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            return Store.ResolveAsync(ManifestUrls, _downloader, ListInstalled(), progress, ct);
        }

        /// <summary>强制刷新远程清单并写盘（返回刷新结果，失败时保留本地清单）。</summary>
        public async Task<BedrockVersionManifest> RefreshManifestAsync(IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var manifest = await Store.ResolveAsync(ManifestUrls, _downloader, ListInstalled(), progress, ct)
                .ConfigureAwait(false);
            progress?.Report("清单就绪：" + manifest.Versions.Count + " 个版本，最新正式版 " +
                             (manifest.LatestRelease ?? "?") + "，缓存 " + Store.ManifestPath);
            return manifest;
        }

        /// <summary>下载隔离版并解压到 versions/&lt;version&gt;，返回版本条目。</summary>
        public async Task<BedrockVersion> InstallIsolatedAsync(BedrockVersion version, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            if (version == null) throw new ArgumentNullException(nameof(version));

            if (!string.IsNullOrWhiteSpace(version.DownloadUrl))
                return await InstallFromUrlAsync(version.DownloadUrl, version.Version, version.Sha256, progress, ct)
                    .ConfigureAwait(false);

            // 清单里没有下载地址（内置清单只带版本信息）时，先看看本机商店版是不是正好是这个版本，是就自动导入
            progress?.Report("该版本没有内置下载地址，检查本机商店版…");
            var store = DetectStoreInstallations().Find(v =>
                string.Equals(v.Version, version.Version, StringComparison.OrdinalIgnoreCase));
            if (store != null)
            {
                progress?.Report("发现本机商店版 " + store.Version + "，直接登记");
                return ImportStore(store.InstallDirectory, store.Version);
            }

            throw new IOException("基岩版 " + version.Version +
                                  " 没有内置下载地址（微软未公开安装包接口）。可用 bedrock install-url <直链> 或 bedrock install-package <本地包> 安装；" +
                                  "商店版安装后执行 bedrock detect 即可自动登记。");
        }

        /// <summary>从直链下载安装包并安装为隔离版。</summary>
        public async Task<BedrockVersion> InstallFromUrlAsync(string url, string version = null, string sha256 = null,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("安装包地址为空", nameof(url));
            if (string.IsNullOrWhiteSpace(version)) version = GuessVersionFromUrl(url);

            var targetDir = Path.Combine(VersionsDir, Util.SafeFileName(version));
            if (Directory.Exists(targetDir) && FindExecutable(targetDir) != null)
                return new BedrockVersion { Id = version, Version = version, InstallDirectory = targetDir };

            Util.EnsureDirectory(CacheDir);
            var pkgPath = Path.Combine(CacheDir, Util.SafeFileName(version) + GuessExtension(url));

            progress?.Report("下载基岩版安装包 " + version + "…");
            await _downloader.DownloadAsync(url, pkgPath, sha256, ct).ConfigureAwait(false);

            var result = InstallFromPackage(pkgPath, version, progress);
            try { File.Delete(pkgPath); } catch { }
            return result;
        }

        /// <summary>从本地安装包（.appx / .msix / .msixbundle / .appxbundle / .zip）安装为隔离版。</summary>
        public BedrockVersion InstallFromPackage(string packagePath, string version = null,
            IProgress<string> progress = null)
        {
            if (string.IsNullOrWhiteSpace(packagePath) || !File.Exists(packagePath))
                throw new IOException("安装包不存在：" + packagePath);

            var ext = Path.GetExtension(packagePath).ToLowerInvariant();
            var bundle = ext == ".msixbundle" || ext == ".appxbundle" || ext == ".appxupload" || ext == ".msixupload";

            // 先解到临时目录，读完 AppxManifest 拿到真实版本号，再决定最终目录
            var temp = Path.Combine(CacheDir, "extract-" + Guid.NewGuid().ToString("N"));
            Util.EnsureDirectory(temp);
            try
            {
                progress?.Report("解包 " + Path.GetFileName(packagePath) + "…");
                if (bundle) ExtractBundle(packagePath, temp, progress);
                else ExtractZip(packagePath, temp);

                if (string.IsNullOrWhiteSpace(version)) version = ReadManifestVersion(temp) ?? GuessVersionFromUrl(packagePath) ?? "custom";
                var targetDir = Path.Combine(VersionsDir, Util.SafeFileName(version));
                Util.EnsureDirectory(VersionsDir);
                if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                Directory.Move(temp, targetDir);

                if (FindExecutable(targetDir) == null)
                    throw new IOException("安装包内没有 Minecraft.Windows.exe，可能不是基岩版客户端包：" + packagePath);

                progress?.Report("基岩版 " + version + " 安装完成: " + targetDir);
                EnsureInstanceData(targetDir);
                var installed = new BedrockVersion
                {
                    Id = version,
                    Version = version,
                    Type = "isolated",
                    FromStore = false,
                    PackageKind = "isolated",
                    InstallDirectory = targetDir,
                    DataDirectory = targetDir
                };
                Store.Upsert(installed);
                return installed;
            }
            finally
            {
                if (Directory.Exists(temp)) { try { Directory.Delete(temp, true); } catch { } }
            }
        }

        /// <summary>
        /// 手动导入安装包到独立实例目录（&lt;bedrock&gt;/instances/&lt;名称&gt;）。
        /// 同一个版本号可以有多个实例，各自拥有独立 mods / config，与商店版互不干扰。
        /// </summary>
        public BedrockVersion ImportPackageToInstance(string packagePath, string instanceName, string version = null,
            IProgress<string> progress = null)
        {
            if (string.IsNullOrWhiteSpace(instanceName))
                throw new ArgumentException("实例名称不能为空", nameof(instanceName));
            if (string.IsNullOrWhiteSpace(packagePath) || !File.Exists(packagePath))
                throw new IOException("安装包不存在：" + packagePath);

            var ext = Path.GetExtension(packagePath).ToLowerInvariant();
            var bundle = ext == ".msixbundle" || ext == ".appxbundle" || ext == ".appxupload" || ext == ".msixupload";

            var temp = Path.Combine(CacheDir, "extract-" + Guid.NewGuid().ToString("N"));
            Util.EnsureDirectory(temp);
            try
            {
                progress?.Report("解包 " + Path.GetFileName(packagePath) + "…");
                if (bundle) ExtractBundle(packagePath, temp, progress);
                else ExtractZip(packagePath, temp);

                if (string.IsNullOrWhiteSpace(version))
                    version = ReadManifestVersion(temp) ?? GuessVersionFromUrl(packagePath) ?? "custom";

                var targetDir = Path.Combine(InstancesDir, Util.SafeFileName(instanceName));
                Util.EnsureDirectory(InstancesDir);
                if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                Directory.Move(temp, targetDir);

                if (FindExecutable(targetDir) == null)
                    throw new IOException("安装包内没有 Minecraft.Windows.exe：" + packagePath);

                EnsureInstanceData(targetDir);
                var instance = new BedrockVersion
                {
                    Id = Util.SafeFileName(instanceName),
                    Version = version,
                    Type = "instance",
                    FromStore = false,
                    PackageKind = "isolated",
                    InstallDirectory = targetDir,
                    DataDirectory = targetDir
                };
                WriteInstanceMetadata(instance);
                Store.Upsert(instance);
                progress?.Report("基岩版实例 " + instanceName + " 已创建：" + targetDir);
                return instance;
            }
            finally
            {
                if (Directory.Exists(temp)) { try { Directory.Delete(temp, true); } catch { } }
            }
        }

        /// <summary>导入商店版：登记已安装目录（不复制文件）。</summary>
        public BedrockVersion ImportStore(string installDirectory, string version = null)
        {
            if (string.IsNullOrWhiteSpace(installDirectory) || !Directory.Exists(installDirectory))
                throw new IOException("商店版安装目录不存在：" + installDirectory);

            var exe = FindExecutable(installDirectory);
            if (exe == null)
                throw new IOException("目录中没有找到 Minecraft.Windows.exe：" + installDirectory);

            var detected = version ?? ReadManifestVersion(installDirectory) ?? DetectStoreVersion(installDirectory);
            var name = Path.GetFileName(installDirectory.TrimEnd(Path.DirectorySeparatorChar)).Split('_')[0];
            var kind = BedrockPackages.Classify(name, installDirectory);
            var record = new BedrockVersion
            {
                Id = "store-" + (detected ?? "unknown"),
                Version = detected ?? "store",
                Type = "store",
                FromStore = true,
                InstallDirectory = installDirectory,
                PackageKind = kind == BedrockPackageKind.Gdk ? "gdk" : "uwp",
                AppUserModelId = BedrockPackages.StoreAppUserModelId,
                IsDevelopment = name.IndexOf("Beta", StringComparison.OrdinalIgnoreCase) >= 0
            };

            Util.EnsureDirectory(ImportedDir);
            var path = Path.Combine(ImportedDir, "store-" + Util.SafeFileName(record.Version) + ".json");
            File.WriteAllText(path, Newtonsoft.Json.JsonConvert.SerializeObject(record, Newtonsoft.Json.Formatting.Indented));
            Store.Upsert(record);
            return record;
        }

        /// <summary>
        /// 扫描系统已安装的基岩版商店包（UWP / GDK）。
        /// 优先用 Get-AppxPackage（能拿到完整包信息），失败时退回 WindowsApps 目录扫描。
        /// </summary>
        public List<BedrockVersion> DetectStoreInstallations()
        {
            var list = new List<BedrockVersion>();
            foreach (var info in BedrockPackages.Detect())
            {
                var version = BedrockPackages.ToVersion(info);
                if (version != null) list.Add(version);
            }
            return list;
        }

        /// <summary>列举已登记的商店版导入记录。</summary>
        public List<BedrockVersion> ListImported()
        {
            var list = new List<BedrockVersion>();
            if (!Directory.Exists(ImportedDir)) return list;
            foreach (var file in Directory.GetFiles(ImportedDir, "*.json"))
            {
                try
                {
                    var v = Newtonsoft.Json.JsonConvert.DeserializeObject<BedrockVersion>(File.ReadAllText(file));
                    if (v != null) list.Add(v);
                }
                catch { }
            }
            return list;
        }

        /// <summary>列举已下载的隔离版。</summary>
        public List<BedrockVersion> ListIsolated()
        {
            var list = new List<BedrockVersion>();
            if (!Directory.Exists(VersionsDir)) return list;
            foreach (var dir in Directory.GetDirectories(VersionsDir))
            {
                if (FindExecutable(dir) == null) continue;
                list.Add(new BedrockVersion
                {
                    Id = Path.GetFileName(dir),
                    Version = Path.GetFileName(dir),
                    Type = "isolated",
                    FromStore = false,
                    PackageKind = "isolated",
                    InstallDirectory = dir,
                    DataDirectory = dir
                });
            }
            return list;
        }

        /// <summary>所有本地可启动的版本：隔离版 + 独立实例 + 已导入的商店版。</summary>
        public List<BedrockVersion> ListInstalled()
        {
            var list = new List<BedrockVersion>();
            list.AddRange(ListIsolated());
            list.AddRange(ListInstances());
            list.AddRange(ListImported());
            return list;
        }

        /// <summary>列举手动导入的独立实例（instances/）。</summary>
        public List<BedrockVersion> ListInstances()
        {
            var list = new List<BedrockVersion>();
            if (!Directory.Exists(InstancesDir)) return list;
            foreach (var dir in Directory.GetDirectories(InstancesDir))
            {
                if (FindExecutable(dir) == null) continue;
                var name = Path.GetFileName(dir);
                var version = ReadInstanceVersion(dir) ?? ReadManifestVersion(dir) ?? name;
                list.Add(new BedrockVersion
                {
                    Id = name,
                    Version = version,
                    Type = "instance",
                    FromStore = false,
                    PackageKind = "isolated",
                    InstallDirectory = dir,
                    DataDirectory = dir
                });
            }
            return list;
        }

        private static void EnsureInstanceData(string installDir)
        {
            Util.EnsureDirectory(Path.Combine(installDir, "mods"));
            Util.EnsureDirectory(Path.Combine(installDir, "config"));
            Util.EnsureDirectory(Path.Combine(installDir, "logs"));
        }

        private static void WriteInstanceMetadata(BedrockVersion instance)
        {
            try
            {
                var path = Path.Combine(instance.InstallDirectory, "instance.json");
                File.WriteAllText(path, Newtonsoft.Json.JsonConvert.SerializeObject(instance, Newtonsoft.Json.Formatting.Indented));
            }
            catch { }
        }

        private static string ReadInstanceVersion(string dir)
        {
            try
            {
                var path = Path.Combine(dir, "instance.json");
                if (!File.Exists(path)) return null;
                var v = Newtonsoft.Json.JsonConvert.DeserializeObject<BedrockVersion>(File.ReadAllText(path));
                return v != null ? v.Version : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>在目录中查找可执行文件。</summary>
        public static string FindExecutable(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
            var exe = Path.Combine(dir, "Minecraft.Windows.exe");
            if (File.Exists(exe)) return exe;
            var found = Directory.GetFiles(dir, "Minecraft.Windows.exe", SearchOption.AllDirectories).FirstOrDefault();
            return found;
        }

        /// <summary>读取 AppxManifest.xml 里的版本号。</summary>
        public static string ReadManifestVersion(string dir)
        {
            try
            {
                var manifest = Path.Combine(dir, "AppxManifest.xml");
                if (!File.Exists(manifest)) return null;
                var text = File.ReadAllText(manifest);
                var m = Regex.Match(text, @"<Identity[^>]*Version=""([^""]+)""");
                if (!m.Success) return null;
                // 商店包版本是 4 段（1.21.50.7），保持原样
                return m.Groups[1].Value;
            }
            catch { return null; }
        }

        private void ExtractBundle(string bundlePath, string targetDir, IProgress<string> progress)
        {
            var tempBundle = Path.Combine(CacheDir, "bundle-" + Guid.NewGuid().ToString("N"));
            Util.EnsureDirectory(tempBundle);
            try
            {
                ExtractZip(bundlePath, tempBundle);
                var arch = Environment.Is64BitOperatingSystem ? "x64" : "x86";
                var packages = Directory.GetFiles(tempBundle, "*.msix", SearchOption.AllDirectories)
                    .Concat(Directory.GetFiles(tempBundle, "*.appx", SearchOption.AllDirectories))
                    .ToList();
                if (packages.Count == 0)
                    throw new IOException("安装包内没有 .msix/.appx 子包：" + bundlePath);

                var pick = packages.FirstOrDefault(p => p.IndexOf("_" + arch + "_", StringComparison.OrdinalIgnoreCase) >= 0)
                           ?? packages.FirstOrDefault(p => p.IndexOf(arch, StringComparison.OrdinalIgnoreCase) >= 0)
                           ?? packages[0];
                progress?.Report("选择架构包 " + Path.GetFileName(pick));
                ExtractZip(pick, targetDir);
            }
            finally
            {
                if (Directory.Exists(tempBundle)) { try { Directory.Delete(tempBundle, true); } catch { } }
            }
        }

        private static void ExtractZip(string zipPath, string targetDir)
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var dest = Path.Combine(targetDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                    Util.EnsureDirectory(Path.GetDirectoryName(dest));
                    entry.ExtractToFile(dest, true);
                }
            }
        }

        private static string GuessExtension(string url)
        {
            var path = url.Split('?')[0];
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return string.IsNullOrEmpty(ext) || ext.Length > 6 ? ".zip" : ext;
        }

        private static string GuessVersionFromUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            var m = Regex.Match(url, @"([0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?)");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static string DetectStoreVersion(string dir)
        {
            // 商店版目录名通常包含版本号（如 Microsoft.MinecraftUWP_1.21.50.0_x64__8wekyb3d8bbwe）
            var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
            var parts = name.Split('_');
            if (parts.Length >= 2 && parts[1].Contains(".")) return parts[1];
            return null;
        }
    }
}