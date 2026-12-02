using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Oxygen.Mods
{
    public class ModpackInfo
    {
        public string Name { get; set; }
        public string MinecraftVersion { get; set; }
        public string Loader { get; set; }      // forge / neoforge / fabric / quilt
        public string LoaderVersion { get; set; }
        public string InstanceDir { get; set; }
    }

    /// <summary>整合包安装：支持 Modrinth (.mrpack) 与 CurseForge (.zip) 两种格式。</summary>
    public class ModpackInstaller
    {
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public ModpackInstaller(LauncherOptions options, Downloader downloader)
        {
            _options = options;
            _downloader = downloader;
        }

        public async Task<ModpackInfo> InstallAsync(string packFile, string instanceDir, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            var ext = Path.GetExtension(packFile)?.ToLowerInvariant();
            if (ext == ".mrpack") return await InstallMrpackAsync(packFile, instanceDir, progress, ct).ConfigureAwait(false);
            if (ext == ".zip") return await InstallCurseForgeAsync(packFile, instanceDir, progress, ct).ConfigureAwait(false);
            throw new NotSupportedException("不支持的整合包格式: " + ext);
        }

        private async Task<ModpackInfo> InstallMrpackAsync(string packFile, string instanceDir, IProgress<string> progress, CancellationToken ct)
        {
            using (var zip = ZipFile.OpenRead(packFile))
            {
                var indexEntry = zip.GetEntry("modrinth.index.json");
                if (indexEntry == null) throw new InvalidOperationException("无效的 mrpack：缺少 modrinth.index.json");
                var json = ReadEntry(indexEntry);
                var index = JObject.Parse(json);

                var name = index["name"]?.Value<string>() ?? Path.GetFileNameWithoutExtension(packFile);
                var deps = index["dependencies"] as JObject;
                var mcVersion = deps?["minecraft"]?.Value<string>();

                var info = new ModpackInfo { Name = name, MinecraftVersion = mcVersion, InstanceDir = instanceDir };
                if (deps != null)
                {
                    if (deps["forge"] != null) { info.Loader = "forge"; info.LoaderVersion = deps["forge"].Value<string>(); }
                    else if (deps["neoforge"] != null) { info.Loader = "neoforge"; info.LoaderVersion = deps["neoforge"].Value<string>(); }
                    else if (deps["fabric-loader"] != null) { info.Loader = "fabric"; info.LoaderVersion = deps["fabric-loader"].Value<string>(); }
                    else if (deps["quilt-loader"] != null) { info.Loader = "quilt"; info.LoaderVersion = deps["quilt-loader"].Value<string>(); }
                }

                Util.EnsureDirectory(instanceDir);
                progress?.Report($"安装整合包 {name} (MC {mcVersion}, {info.Loader} {info.LoaderVersion})");

                // 1. 覆盖文件 overrides / client-overrides
                foreach (var entry in zip.Entries)
                {
                    var p = entry.FullName;
                    if (p.StartsWith("overrides/") || p.StartsWith("client-overrides/"))
                    {
                        var rel = p.Substring(p.IndexOf('/') + 1);
                        if (string.IsNullOrEmpty(rel) || entry.Name == "") continue;
                        ExtractEntry(entry, Path.Combine(instanceDir, rel));
                    }
                }

                // 2. 下载 files 列表中的文件
                var files = index["files"] as JArray;
                if (files != null)
                {
                    int n = 0;
                    foreach (var f in files)
                    {
                        ct.ThrowIfCancellationRequested();
                        n++;
                        var env = f["env"] as JObject;
                        if (env?["client"]?.Value<string>() == "unsupported") continue;
                        var relPath = f["path"]?.Value<string>();
                        if (string.IsNullOrEmpty(relPath)) continue;

                        var dest = Path.Combine(instanceDir, SafeRel(relPath));
                        Util.EnsureDirectory(Path.GetDirectoryName(dest));
                        var sha1 = f["hashes"]?["sha1"]?.Value<string>();

                        var downloadUrl = (f["downloads"] as JArray)?.FirstOrDefault()?.Value<string>();
                        if (string.IsNullOrEmpty(downloadUrl) && !string.IsNullOrEmpty(sha1))
                            downloadUrl = await ResolveModrinthByHashAsync(sha1, ct).ConfigureAwait(false);

                        if (string.IsNullOrEmpty(downloadUrl)) continue;
                        progress?.Report($"下载 [{n}/{files.Count}] {relPath}");
                        await _downloader.DownloadAsync(downloadUrl, dest, sha1, ct).ConfigureAwait(false);
                    }
                }

                progress?.Report("整合包安装完成: " + instanceDir);
                return info;
            }
        }

        private async Task<ModpackInfo> InstallCurseForgeAsync(string packFile, string instanceDir, IProgress<string> progress, CancellationToken ct)
        {
            using (var zip = ZipFile.OpenRead(packFile))
            {
                var manifestEntry = zip.GetEntry("manifest.json");
                if (manifestEntry == null) throw new InvalidOperationException("无效的 CurseForge 整合包：缺少 manifest.json");
                var manifest = JObject.Parse(ReadEntry(manifestEntry));

                var name = manifest["name"]?.Value<string>() ?? Path.GetFileNameWithoutExtension(packFile);
                var mcVersion = manifest["minecraft"]?["version"]?.Value<string>();
                var loaderRaw = manifest["minecraft"]?["modLoaders"]?.FirstOrDefault()?["id"]?.Value<string>();

                var info = new ModpackInfo { Name = name, MinecraftVersion = mcVersion, InstanceDir = instanceDir };
                if (!string.IsNullOrEmpty(loaderRaw))
                {
                    if (loaderRaw.StartsWith("forge-")) { info.Loader = "forge"; info.LoaderVersion = loaderRaw.Substring(6); }
                    else if (loaderRaw.StartsWith("neoforge-")) { info.Loader = "neoforge"; info.LoaderVersion = loaderRaw.Substring(9); }
                    else if (loaderRaw.StartsWith("fabric-")) { info.Loader = "fabric"; info.LoaderVersion = loaderRaw.Substring(7); }
                }

                Util.EnsureDirectory(instanceDir);
                progress?.Report($"安装整合包 {name} (MC {mcVersion}, {info.Loader} {info.LoaderVersion})");

                // 1. overrides
                foreach (var entry in zip.Entries)
                {
                    var p = entry.FullName;
                    if (p.StartsWith("overrides/"))
                    {
                        var rel = p.Substring("overrides/".Length);
                        if (string.IsNullOrEmpty(rel) || entry.Name == "") continue;
                        ExtractEntry(entry, Path.Combine(instanceDir, rel));
                    }
                }

                // 2. files（使用 manifest 内的直链）
                var files = manifest["files"] as JArray;
                if (files != null)
                {
                    int n = 0;
                    foreach (var f in files)
                    {
                        ct.ThrowIfCancellationRequested();
                        n++;
                        var url = f["downloadUrl"]?.Value<string>();
                        if (string.IsNullOrEmpty(url)) continue;
                        var fileName = Path.GetFileName(new Uri(url).AbsolutePath);
                        var dest = Path.Combine(instanceDir, "mods", Util.SafeFileName(fileName));
                        Util.EnsureDirectory(Path.GetDirectoryName(dest));
                        progress?.Report($"下载 [{n}/{files.Count}] {fileName}");
                        await _downloader.DownloadAsync(url, dest, null, ct).ConfigureAwait(false);
                    }
                }

                progress?.Report("整合包安装完成: " + instanceDir);
                return info;
            }
        }

        private async Task<string> ResolveModrinthByHashAsync(string sha1, CancellationToken ct)
        {
            try
            {
                var json = await _downloader.GetStringAsync($"https://api.modrinth.com/v2/version_file/{sha1}?algorithm=sha1", ct).ConfigureAwait(false);
                var obj = JObject.Parse(json);
                return obj["url"]?.Value<string>();
            }
            catch { return null; }
        }

        private static string ReadEntry(ZipArchiveEntry entry)
        {
            using (var sr = new StreamReader(entry.Open()))
                return sr.ReadToEnd();
        }

        private static void ExtractEntry(ZipArchiveEntry entry, string dest)
        {
            Util.EnsureDirectory(Path.GetDirectoryName(Path.GetFullPath(dest)));
            entry.ExtractToFile(dest, true);
        }

        private static string SafeRel(string rel)
        {
            var normalized = rel.Replace('\\', '/').TrimStart('/');
            if (normalized.Split('/').Any(seg => seg == ".."))
                throw new InvalidOperationException("非法的整合包路径: " + rel);
            return normalized.Replace('/', Path.DirectorySeparatorChar);
        }
    }
}