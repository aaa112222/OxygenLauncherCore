using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Oxygen
{
    /// <summary>Java 运行时下载结果。</summary>
    public class JavaInstallResult
    {
        public string Component { get; set; }
        public string JavaExecutable { get; set; }
        public int MajorVersion { get; set; }
        public string Directory { get; set; }

        public string ToText()
        {
            return "Java " + MajorVersion + "（" + Component + "）: " + JavaExecutable;
        }
    }

    /// <summary>
    /// Java 自动下载：解析 Mojang 官方 runtime 清单（java-runtime-*），
    /// 按目标主版本挑选最合适的组件，下载到 &lt;mc&gt;/runtime/&lt;component&gt;/ 并返回可执行文件路径。
    /// 清单地址与下载走与游戏相同的镜像/代理，无需额外依赖。
    /// </summary>
    public class JavaInstaller
    {
        public const string OfficialRuntimeManifest =
            "https://launchermeta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";

        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public JavaInstaller(LauncherOptions options, Downloader downloader)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        }

        public string RuntimeManifestUrl { get; set; } = OfficialRuntimeManifest;

        /// <summary>组件优先级：越靠前越优先。</summary>
        private static readonly Dictionary<int, string[]> ComponentPreference = new Dictionary<int, string[]>
        {
            { 8, new[] { "jre-legacy", "java-runtime-gamma" } },
            { 16, new[] { "java-runtime-alpha" } },
            { 17, new[] { "java-runtime-beta", "java-runtime-gamma" } },
            { 21, new[] { "java-runtime-delta", "java-runtime-epsilon", "java-runtime-gamma" } },
            { 22, new[] { "java-runtime-zeta", "java-runtime-delta" } },
            { 25, new[] { "java-runtime-epsilon", "java-runtime-zeta" } }
        };

        /// <summary>确保指定主版本的 Java 已存在；已存在则直接返回。</summary>
        public async Task<JavaInstallResult> EnsureAsync(int majorVersion, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var existing = FindInstalled(majorVersion);
            if (existing != null)
            {
                progress?.Report("已存在 Java " + majorVersion + "：" + existing.JavaExecutable);
                return existing;
            }
            return await InstallAsync(majorVersion, progress, ct).ConfigureAwait(false);
        }

        /// <summary>在 &lt;mc&gt;/runtime 下查找已安装的指定主版本 Java。</summary>
        public JavaInstallResult FindInstalled(int majorVersion)
        {
            var root = _options.JavaInstallDir;
            if (!Directory.Exists(root)) return null;
            foreach (var dir in Directory.GetDirectories(root))
            {
                var exe = Path.Combine(dir, "bin", Util.IsWindows() ? "javaw.exe" : "java");
                if (!File.Exists(exe)) exe = Path.Combine(dir, "bin", "java.exe");
                if (!File.Exists(exe)) continue;

                var actual = JavaResolver.ProbeMajor(exe);
                if (actual == majorVersion)
                {
                    return new JavaInstallResult
                    {
                        Component = Path.GetFileName(dir),
                        Directory = dir,
                        JavaExecutable = exe,
                        MajorVersion = actual
                    };
                }
            }
            return null;
        }

        /// <summary>下载并安装指定主版本的 Java 运行时。</summary>
        public async Task<JavaInstallResult> InstallAsync(int majorVersion, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            if (majorVersion <= 0) throw new ArgumentException("Java 主版本无效", nameof(majorVersion));

            progress?.Report("读取 Java 运行时清单…");
            var all = JObject.Parse(await _downloader.GetStringAsync(RuntimeManifestUrl, ct).ConfigureAwait(false));

            var platform = Util.IsWindows() ? "windows-x64" : "linux";
            var platformNode = all[platform] as JObject
                               ?? all["windows-x64"] as JObject;
            if (platformNode == null)
                throw new IOException("Java 运行时清单中没有适用于 " + platform + " 的条目");

            var component = PickComponent(platformNode, majorVersion);
            if (component == null)
                throw new IOException("未找到适用于 Java " + majorVersion + " 的官方运行时组件");

            var entry = ((JArray)platformNode[component]).FirstOrDefault() as JObject;
            var manifestUrl = (string)entry?["manifest"]?["url"];
            if (string.IsNullOrEmpty(manifestUrl))
                throw new IOException("运行时组件 " + component + " 缺少清单地址");

            progress?.Report("下载 " + component + " 清单…");
            var manifest = JObject.Parse(await _downloader.GetStringAsync(manifestUrl, ct).ConfigureAwait(false));

            var targetDir = Path.Combine(_options.JavaInstallDir, component);
            Util.EnsureDirectory(targetDir);

            var files = manifest["files"] as JObject;
            if (files == null) throw new IOException("运行时清单缺少 files 字段");

            var downloads = new List<KeyValuePair<string, JObject>>();
            foreach (var prop in files.Properties())
            {
                var node = prop.Value as JObject;
                if (node == null) continue;
                if ((string)node["type"] != "file") continue;
                downloads.Add(new KeyValuePair<string, JObject>(prop.Name, node));
            }

            var total = downloads.Count;
            var done = 0;
            progress?.Report("开始下载 Java " + majorVersion + "（" + total + " 个文件）…");

            foreach (var item in downloads)
            {
                ct.ThrowIfCancellationRequested();
                var raw = item.Value["downloads"]?["raw"] as JObject;
                var url = (string)raw?["url"];
                if (string.IsNullOrEmpty(url)) continue;

                var rel = item.Key.Replace('/', Path.DirectorySeparatorChar);
                var dest = Path.Combine(targetDir, rel);
                await _downloader.DownloadAsync(url, dest, (string)raw["sha1"], ct).ConfigureAwait(false);

                done++;
                if (done % 20 == 0 || done == total)
                    progress?.Report("Java 下载进度 " + done + "/" + total);
            }

            var exe = Path.Combine(targetDir, "bin", Util.IsWindows() ? "javaw.exe" : "java");
            if (!File.Exists(exe)) exe = Path.Combine(targetDir, "bin", "java.exe");
            if (!File.Exists(exe))
                throw new IOException("Java 运行时下载完成但未找到 bin/" + (Util.IsWindows() ? "javaw.exe" : "java"));

            var actualMajor = JavaResolver.ProbeMajor(exe);
            progress?.Report("Java " + majorVersion + " 安装完成：" + exe);

            return new JavaInstallResult
            {
                Component = component,
                Directory = targetDir,
                JavaExecutable = exe,
                MajorVersion = actualMajor > 0 ? actualMajor : majorVersion
            };
        }

        private static string PickComponent(JObject platformNode, int majorVersion)
        {
            string[] preferred;
            if (!ComponentPreference.TryGetValue(majorVersion, out preferred))
                preferred = new[] { "java-runtime-gamma", "java-runtime-delta" };

            foreach (var name in preferred)
                if (platformNode[name] is JArray arr && arr.Count > 0)
                    return name;

            foreach (var prop in platformNode.Properties())
            {
                if (prop.Value is JArray arr && arr.Count > 0 && prop.Name.StartsWith("java-runtime", StringComparison.OrdinalIgnoreCase))
                    return prop.Name;
            }
            return null;
        }
    }
}