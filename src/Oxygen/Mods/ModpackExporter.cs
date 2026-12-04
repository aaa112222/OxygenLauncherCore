using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Oxygen.Mods
{
    /// <summary>导出 .mrpack 的结果。</summary>
    public class ModpackExportResult
    {
        public string FilePath { get; set; }
        public string Name { get; set; }
        public int FileCount { get; set; }
        public int OverrideCount { get; set; }
        public int SkippedCount { get; set; }
        public long Size { get; set; }

        public string ToText()
        {
            return "已导出整合包 " + Name + " → " + FilePath +
                   "（" + (Size / 1048576.0).ToString("F1") + " MB，" +
                   FileCount + " 个 Modrinth 引用，" + OverrideCount + " 个覆盖文件" +
                   (SkippedCount > 0 ? "，其中 " + SkippedCount + " 个 Mod 未收录 Modrinth（已放入 overrides）" : "") + "）";
        }
    }

    /// <summary>
    /// 把现有实例导出为 Modrinth 格式（.mrpack），可直接分享给他人用本核心安装。
    /// mods 中的文件先在 Modrinth 按 SHA1 反查版本，能查到的写入 files（只记下载地址），
    /// 查不到的自定义 jar 连同 config / resourcepacks 一起打进 overrides。
    /// </summary>
    public static class ModpackExporter
    {
        private const string IndexFileName = "modrinth.index.json";
        private const string OverridesFolder = "overrides";

        private static readonly string[] OverrideDirs = { "config", "resourcepacks", "shaderpacks", "defaultconfigs" };

        public static async Task<ModpackExportResult> ExportAsync(Downloader downloader, string instanceDir,
            string name, string minecraftVersion, string loader, string loaderVersion,
            string destPath = null, string summary = null, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            if (downloader == null) throw new ArgumentNullException(nameof(downloader));
            if (string.IsNullOrWhiteSpace(instanceDir) || !Directory.Exists(instanceDir))
                throw new DirectoryNotFoundException("实例目录不存在: " + instanceDir);
            if (string.IsNullOrWhiteSpace(minecraftVersion))
                throw new ArgumentException("缺少游戏版本，无法生成整合包", nameof(minecraftVersion));

            var packName = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(instanceDir.TrimEnd(Path.DirectorySeparatorChar)) : name.Trim();
            if (string.IsNullOrWhiteSpace(destPath))
                destPath = Path.Combine(instanceDir, Util.SafeFileName(packName) + ".mrpack");
            destPath = Path.GetFullPath(destPath);
            if (File.Exists(destPath)) throw new IOException("目标文件已存在，不会覆盖: " + destPath);

            var parent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(parent)) Util.EnsureDirectory(parent);

            var modsDir = Path.Combine(instanceDir, "mods");
            var modFiles = new List<JObject>();
            var overrideFiles = new List<string>();     // 相对实例目录的路径
            var skipped = 0;

            if (Directory.Exists(modsDir))
            {
                var jars = Directory.GetFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly);
                int n = 0;
                foreach (var jar in jars)
                {
                    ct.ThrowIfCancellationRequested();
                    n++;
                    var fileName = Path.GetFileName(jar);
                    progress?.Report("解析 Mod [" + n + "/" + jars.Length + "] " + fileName);

                    var sha1 = Sha1(jar);
                    var resolved = await ResolveModrinthVersionAsync(downloader, sha1, ct).ConfigureAwait(false);
                    if (resolved != null)
                    {
                        modFiles.Add(new JObject
                        {
                            ["path"] = "mods/" + fileName,
                            ["hashes"] = new JObject
                            {
                                ["sha1"] = sha1,
                                ["sha512"] = Sha512(jar)
                            },
                            ["env"] = new JObject
                            {
                                ["client"] = "required",
                                ["server"] = "required"
                            },
                            ["downloads"] = new JArray(resolved.Value<string>("url")),
                            ["fileSize"] = new FileInfo(jar).Length
                        });
                    }
                    else
                    {
                        overrideFiles.Add(Path.Combine("mods", fileName));
                        skipped++;
                    }
                }
            }

            foreach (var dir in OverrideDirs)
            {
                var full = Path.Combine(instanceDir, dir);
                if (!Directory.Exists(full)) continue;
                foreach (var file in Directory.GetFiles(full, "*", SearchOption.AllDirectories))
                    overrideFiles.Add(RelPath(instanceDir, file));
            }

            var index = new JObject
            {
                ["formatVersion"] = 1,
                ["game"] = "minecraft",
                ["versionId"] = "1.0.0",
                ["name"] = packName,
                ["summary"] = string.IsNullOrWhiteSpace(summary) ? ("由 Oxygen Launcher Core 导出的整合包（" + packName + "）") : summary,
                ["files"] = new JArray(modFiles),
                ["dependencies"] = BuildDependencies(minecraftVersion, loader, loaderVersion)
            };

            var temp = destPath + ".tmp";
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }

            progress?.Report("正在写入 " + Path.GetFileName(destPath) + " ...");
            using (var zip = new ZipArchive(new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None),
                ZipArchiveMode.Create))
            {
                var indexEntry = zip.CreateEntry(IndexFileName, CompressionLevel.Optimal);
                using (var writer = new StreamWriter(indexEntry.Open(), new UTF8Encoding(false)))
                    writer.Write(index.ToString(Formatting.Indented));

                foreach (var rel in overrideFiles)
                {
                    var src = Path.Combine(instanceDir, rel);
                    if (!File.Exists(src)) continue;
                    var entry = zip.CreateEntry(OverridesFolder + "/" + rel.Replace('\\', '/'), CompressionLevel.Optimal);
                    using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var output = entry.Open())
                        input.CopyTo(output);
                }
            }

            if (File.Exists(destPath)) File.Delete(destPath);
            File.Move(temp, destPath);

            var result = new ModpackExportResult
            {
                FilePath = destPath,
                Name = packName,
                FileCount = modFiles.Count,
                OverrideCount = overrideFiles.Count,
                SkippedCount = skipped,
                Size = new FileInfo(destPath).Length
            };
            progress?.Report("写入完成: " + Path.GetFileName(destPath));
            return result;
        }

        private static JObject BuildDependencies(string minecraftVersion, string loader, string loaderVersion)
        {
            var deps = new JObject { ["minecraft"] = minecraftVersion };
            var kind = (loader ?? "vanilla").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(loaderVersion)) return deps;

            switch (kind)
            {
                case "fabric": deps["fabric-loader"] = loaderVersion; break;
                case "quilt": deps["quilt-loader"] = loaderVersion; break;
                case "forge": deps["forge"] = loaderVersion; break;
                case "neoforge": deps["neoforge"] = loaderVersion; break;
            }
            return deps;
        }

        private static async Task<JObject> ResolveModrinthVersionAsync(Downloader downloader, string sha1,
            CancellationToken ct)
        {
            try
            {
                var json = await downloader
                    .GetStringAsync("https://api.modrinth.com/v2/version_file/" + sha1 + "?algorithm=sha1", ct)
                    .ConfigureAwait(false);
                var obj = JObject.Parse(json);
                var file = (obj["files"] as JArray)?
                    .OfType<JObject>()
                    .FirstOrDefault(f => string.Equals(f["hashes"]?["sha1"]?.Value<string>(), sha1,
                        StringComparison.OrdinalIgnoreCase));
                var url = file?["url"]?.Value<string>();
                if (string.IsNullOrEmpty(url)) return null;
                return new JObject { ["url"] = url };
            }
            catch
            {
                return null;
            }
        }

        private static string RelPath(string root, string file)
        {
            var full = Path.GetFullPath(file);
            var basePath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.StartsWith(basePath, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(basePath.Length)
                : Path.GetFileName(file);
        }

        private static string Sha1(string path)
        {
            using (var sha = SHA1.Create())
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                return ToHex(sha.ComputeHash(stream));
        }

        private static string Sha512(string path)
        {
            using (var sha = SHA512.Create())
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                return ToHex(sha.ComputeHash(stream));
        }

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}