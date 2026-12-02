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
        /// 内置清单候选地址。官方从未提供公开的基岩版清单接口，
        /// 这里的地址都可能失效，因此清单失败时会给出「本地安装包 / 商店版导入」两条兜底路径。
        /// </summary>
        public static readonly string[] DefaultManifestUrls =
        {
            "https://minecraft.azureedge.net/bin-win/versions.json"
        };

        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public BedrockVersionProvider(LauncherOptions options, Downloader downloader)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        }

        /// <summary>按优先级返回清单地址：选项 → 配置文件 → 内置候选。</summary>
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
        public string ImportedDir => Path.Combine(RootDir, "imported");
        public string CacheDir => Path.Combine(RootDir, "cache");

        /// <summary>拉取并解析版本清单（多个候选地址依次尝试）。</summary>
        public async Task<BedrockVersionManifest> GetManifestAsync(IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var errors = new List<string>();
            foreach (var url in ManifestUrls)
            {
                progress?.Report("读取基岩版版本清单: " + url);
                try
                {
                    var json = await _downloader.GetStringAsync(url, ct).ConfigureAwait(false);
                    return BedrockVersionManifest.Parse(json);
                }
                catch (Exception ex)
                {
                    errors.Add(url + " -> " + ex.Message);
                }
            }
            throw new IOException(
                "基岩版版本清单不可用（官方没有公开清单接口，候选地址可能已失效）。\n" +
                "可改用以下任一方式，都不需要微软商店：\n" +
                "  1) bedrock install-package <本地 .msix/.appx/.msixbundle/.zip> [版本号]\n" +
                "  2) bedrock install-url <安装包直链> [版本号]\n" +
                "  3) 配置 bedrockManifestUrl 指向你自己的清单服务\n" +
                "尝试记录:\n  " + string.Join("\n  ", errors));
        }

        /// <summary>下载隔离版并解压到 versions/&lt;version&gt;，返回版本条目。</summary>
        public async Task<BedrockVersion> InstallIsolatedAsync(BedrockVersion version, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            if (version == null) throw new ArgumentNullException(nameof(version));
            if (string.IsNullOrWhiteSpace(version.DownloadUrl))
                throw new IOException("该版本没有可用的下载地址，请改用 bedrock install-package 或商店版导入");

            return await InstallFromUrlAsync(version.DownloadUrl, version.Version, version.Sha256, progress, ct)
                .ConfigureAwait(false);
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
                return new BedrockVersion
                {
                    Id = version,
                    Version = version,
                    Type = "isolated",
                    FromStore = false,
                    InstallDirectory = targetDir
                };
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
            var record = new BedrockVersion
            {
                Id = "store-" + (detected ?? "unknown"),
                Version = detected ?? "store",
                Type = "store",
                FromStore = true,
                InstallDirectory = installDirectory
            };

            Util.EnsureDirectory(ImportedDir);
            var path = Path.Combine(ImportedDir, "store-" + Util.SafeFileName(record.Version) + ".json");
            File.WriteAllText(path, Newtonsoft.Json.JsonConvert.SerializeObject(record, Newtonsoft.Json.Formatting.Indented));
            return record;
        }

        /// <summary>扫描 WindowsApps，找出机器上已安装的商店版（无需手动输入路径）。</summary>
        public List<BedrockVersion> DetectStoreInstallations()
        {
            var list = new List<BedrockVersion>();
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            if (!Directory.Exists(root)) return list;
            try
            {
                foreach (var dir in Directory.GetDirectories(root, "Microsoft.MinecraftUWP_*"))
                {
                    if (FindExecutable(dir) == null) continue;
                    var version = ReadManifestVersion(dir) ?? DetectStoreVersion(dir);
                    list.Add(new BedrockVersion
                    {
                        Id = "store-" + (version ?? "unknown"),
                        Version = version ?? "store",
                        Type = "store",
                        FromStore = true,
                        InstallDirectory = dir
                    });
                }
            }
            catch (UnauthorizedAccessException)
            {
                // WindowsApps 默认禁止枚举，此时只能手动指定路径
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
                    InstallDirectory = dir
                });
            }
            return list;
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