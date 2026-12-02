using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Oxygen.Loaders
{
    /// <summary>Forge / NeoForge：下载官方安装器并以 --installClient 模式自动安装。</summary>
    public class ForgeInstaller
    {
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public ForgeInstaller(LauncherOptions options, Downloader downloader)
        {
            _options = options;
            _downloader = downloader;
        }

        /// <summary>
        /// 安装 Forge。
        /// </summary>
        /// <param name="mcVersion">例如 1.20.1</param>
        /// <param name="forgeVersion">例如 47.2.0</param>
        public async Task<string> InstallForgeAsync(string mcVersion, string forgeVersion, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            // Forge 的 maven 版本名在不同时代格式不一致：
            //   现代 (1.13+) 为 {mc}-{forge}，旧版 (<=1.12.2) 部分为 {mc}-{forge}-{mc}。
            var fulls = new[]
            {
                mcVersion + "-" + forgeVersion,
                mcVersion + "-" + forgeVersion + "-" + mcVersion
            };
            var urls = fulls.Select(f => $"https://maven.minecraftforge.net/net/minecraftforge/forge/{f}/forge-{f}-installer.jar").ToArray();
            return await InstallFromInstallerAsync(urls, mcVersion, "forge", progress, ct).ConfigureAwait(false);
        }

        /// <summary>
        /// 安装 NeoForge。
        /// </summary>
        /// <param name="forgeVersion">例如 20.4.237</param>
        public async Task<string> InstallNeoForgeAsync(string mcVersion, string forgeVersion, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            // NeoForge 的 maven 坐标在不同时期不同：
            //   1.20.2+ 为 net/neoforged/neoforge/{ver}/neoforge-{ver}-installer.jar
            //   1.20.1  为 net/neoforged/forge/{mc-ver}/forge-{mc-ver}-installer.jar（版本号带 mc 前缀，如 1.20.1-47.1.106）
            var v = (forgeVersion ?? "").Trim();
            var hasMcPrefix = !string.IsNullOrEmpty(mcVersion)
                && v.StartsWith(mcVersion + "-", StringComparison.OrdinalIgnoreCase);

            string[] urls;
            if (hasMcPrefix)
            {
                urls = new[] { $"https://maven.neoforged.net/releases/net/neoforged/forge/{v}/forge-{v}-installer.jar" };
            }
            else
            {
                urls = new[]
                {
                    $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{v}/neoforge-{v}-installer.jar",
                    $"https://maven.neoforged.net/releases/net/neoforged/forge/{mcVersion}-{v}/forge-{mcVersion}-{v}-installer.jar"
                };
            }
            return await InstallFromInstallerAsync(urls, mcVersion, "neoforge", progress, ct).ConfigureAwait(false);
        }

        private async Task<string> InstallFromInstallerAsync(string[] urls, string mcVersion, string kind, IProgress<string> progress, CancellationToken ct)
        {
            var tmpDir = Path.Combine(Path.GetTempPath(), "oxygen-installer-" + kind);
            Util.EnsureDirectory(tmpDir);

            // 依次尝试候选下载地址，任一成功即停止。
            string installerJar = null;
            Exception lastError = null;
            foreach (var url in urls)
            {
                var jar = Path.Combine(tmpDir, Path.GetFileName(new Uri(url).AbsolutePath));
                progress?.Report($"下载 {kind} 安装器: {Path.GetFileName(jar)}");
                try
                {
                    await _downloader.DownloadAsync(url, jar, null, ct).ConfigureAwait(false);
                    installerJar = jar;
                    lastError = null;
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    try { if (File.Exists(jar)) File.Delete(jar); } catch { }
                }
            }
            if (installerJar == null)
                throw new IOException($"{kind} 安装器下载失败，已尝试: {string.Join("; ", urls)}", lastError);

            // 旧版 Forge（SimpleInstaller spec 1，<=1.12.2）不支持 --installClient，
            // 只能解析内置 install_profile.json + universal jar 手动部署。
            if (kind == "forge" && IsLegacyInstaller(installerJar))
            {
                progress?.Report("检测到旧版 Forge 安装器，改用内置元数据部署...");
                return await InstallLegacyAsync(installerJar, progress, ct).ConfigureAwait(false);
            }

            // 现代 Forge/NeoForge 安装器要求目标目录存在 launcher_profiles.json（官方启动器生成）
            var launcherProfiles = Path.Combine(_options.MinecraftDirectory, "launcher_profiles.json");
            if (!File.Exists(launcherProfiles))
                File.WriteAllText(launcherProfiles, "{\"profiles\":{},\"settings\":{},\"version\":3}");

            progress?.Report($"运行 {kind} 安装器（--installClient）...");
            var extraArgs = new List<string>();
            if (kind == "neoforge")
            {
                await PreDownloadInstallerLibrariesAsync(installerJar, kind, progress, ct).ConfigureAwait(false);
                extraArgs.Add("--offline");
            }

            var java = JavaResolver.ToConsoleJava(JavaResolver.FindForMc(_options, mcVersion));

            var before = new DirectoryInfo(_options.VersionsDir).Exists
                ? Directory.GetDirectories(_options.VersionsDir).Select(d => Path.GetFileName(d)).ToHashSet()
                : new HashSet<string>();

            var psi = new ProcessStartInfo
            {
                FileName = java,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.Arguments = Util.BuildArgs(new[] { "-jar", installerJar, "--installClient", _options.MinecraftDirectory }.Concat(extraArgs).ToArray());

            using (var proc = new Process { StartInfo = psi, EnableRaisingEvents = true })
            {
                proc.OutputDataReceived += (s, e) => { if (e.Data != null) progress?.Report(e.Data); };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) progress?.Report(e.Data); };
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                await Task.Run(() => proc.WaitForExit(), ct).ConfigureAwait(false);
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException($"{kind} 安装器退出码 {proc.ExitCode}");
            }

            // 找到安装器新建的版本 id
            var after = Directory.GetDirectories(_options.VersionsDir).Select(d => Path.GetFileName(d)).ToList();
            var newDirs = after.Where(d => !before.Contains(d)).ToList();
            var versionId = newDirs.FirstOrDefault(d => d.IndexOf(kind, StringComparison.OrdinalIgnoreCase) >= 0)
                            ?? newDirs.OrderByDescending(d => Directory.GetLastWriteTime(Path.Combine(_options.VersionsDir, d))).FirstOrDefault();

            if (string.IsNullOrEmpty(versionId))
            {
                var baseName = Path.GetFileNameWithoutExtension(installerJar);
                if (baseName.EndsWith("-installer", StringComparison.OrdinalIgnoreCase))
                    baseName = baseName.Substring(0, baseName.Length - "-installer".Length);
                versionId = kind == "forge" ? $"{mcVersion}-forge" : baseName;
            }

            progress?.Report($"{kind} 安装完成，版本 id: {versionId}");
            return versionId;
        }

        /// <summary>判断安装器是否为旧版 SimpleInstaller（install_profile.json 顶层含 versionInfo）。</summary>
        private static bool IsLegacyInstaller(string jarPath)
        {
            using (var zip = ZipFile.OpenRead(jarPath))
            {
                var entry = zip.Entries.FirstOrDefault(e => e.FullName == "install_profile.json");
                if (entry == null) return false;
                using (var sr = new StreamReader(entry.Open()))
                {
                    var obj = JObject.Parse(sr.ReadToEnd());
                    return obj["versionInfo"] != null;
                }
            }
        }

        /// <summary>旧版 Forge 手动部署：解析 install_profile.json，写入版本 JSON，提取 universal jar 到 forge 库。</summary>
        private async Task<string> InstallLegacyAsync(string installerJar, IProgress<string> progress, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            string versionJson;
            string universalEntryName;

            using (var zip = ZipFile.OpenRead(installerJar))
            {
                var profile = zip.Entries.FirstOrDefault(e => e.FullName == "install_profile.json");
                if (profile == null) throw new InvalidOperationException("install_profile.json 不存在");

                string profileJson;
                using (var sr = new StreamReader(profile.Open()))
                    profileJson = sr.ReadToEnd();

                var obj = JObject.Parse(profileJson);
                var versionInfo = obj["versionInfo"] as JObject;
                if (versionInfo == null) throw new InvalidOperationException("install_profile.json 缺少 versionInfo");

                // 过滤服务端专用库（clientreq == false），避免无谓下载
                var libs = versionInfo["libraries"] as JArray;
                if (libs != null)
                {
                    var kept = libs.Where(l =>
                    {
                        var o = l as JObject;
                        return o == null || o["clientreq"]?.Type != JTokenType.Boolean || (bool)o["clientreq"];
                    }).ToArray();
                    versionInfo["libraries"] = new JArray(kept);
                }

                versionJson = versionInfo.ToString(Formatting.None);

                // 内嵌的 forge universal jar（位于 jar 根目录）
                universalEntryName = zip.Entries
                    .Select(e => e.FullName)
                    .FirstOrDefault(n => !n.Contains("/") && n.EndsWith("-universal.jar", StringComparison.OrdinalIgnoreCase));
            }

            var versionId = (string)((JObject)JObject.Parse(versionJson))["id"];
            if (string.IsNullOrEmpty(versionId))
                throw new InvalidOperationException("versionInfo 缺少 id");

            // 写入版本 JSON
            Util.EnsureDirectory(_options.VersionDir(versionId));
            File.WriteAllText(_options.VersionJsonPath(versionId), versionJson);
            progress?.Report("写入版本 JSON: " + versionId);

            // 提取 universal jar 到 forge 库路径（maven 主 jar 404，仅 universal 分类可用）
            if (!string.IsNullOrEmpty(universalEntryName))
            {
                var fileName = Path.GetFileName(universalEntryName);
                var forgeVer = fileName;
                if (forgeVer.StartsWith("forge-", StringComparison.OrdinalIgnoreCase))
                    forgeVer = forgeVer.Substring("forge-".Length);
                if (forgeVer.EndsWith("-universal.jar", StringComparison.OrdinalIgnoreCase))
                    forgeVer = forgeVer.Substring(0, forgeVer.Length - "-universal.jar".Length);

                if (!string.IsNullOrEmpty(forgeVer))
                {
                    var rel = $"net/minecraftforge/forge/{forgeVer}/forge-{forgeVer}.jar";
                    var libPath = Path.Combine(_options.LibrariesDir, rel.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(libPath) || new FileInfo(libPath).Length == 0)
                    {
                        Util.EnsureDirectory(Path.GetDirectoryName(libPath));
                        using (var zip = ZipFile.OpenRead(installerJar))
                        {
                            var entry = zip.GetEntry(universalEntryName);
                            using (var src = entry.Open())
                            using (var dst = File.Create(libPath))
                                src.CopyTo(dst);
                        }
                        progress?.Report("提取 forge 库: " + Path.GetFileName(libPath));
                    }
                }
            }

            progress?.Report("forge 安装完成，版本 id: " + versionId);
            return versionId;
        }

        /// <summary>
        /// 解析安装器内置的 version.json 与 install_profile.json，经镜像链路预下载全部依赖库，
        /// 供 --offline 安装使用（NeoForge 安装器硬编码从 maven.neoforged.net 拉取，直连常超时）。
        /// </summary>
        private async Task PreDownloadInstallerLibrariesAsync(string installerJar, string kind, IProgress<string> progress, CancellationToken ct)
        {
            string versionJson = null;
            string profileJson = null;
            using (var zip = ZipFile.OpenRead(installerJar))
            {
                var e1 = zip.GetEntry("version.json");
                if (e1 != null)
                    using (var sr = new StreamReader(e1.Open())) versionJson = sr.ReadToEnd();
                var e2 = zip.GetEntry("install_profile.json");
                if (e2 != null)
                    using (var sr = new StreamReader(e2.Open())) profileJson = sr.ReadToEnd();
            }

            // 目标路径 -> { url, path, sha1 }，同一路径只保留一份
            var items = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

            Action<JArray> collect = libs =>
            {
                if (libs == null) return;
                foreach (var token in libs)
                {
                    var lib = token as JObject;
                    if (lib == null) continue;
                    var artifact = lib["downloads"]?["artifact"] as JObject;
                    var path = (string)artifact?["path"];
                    var url = (string)artifact?["url"];
                    var sha1 = (string)artifact?["sha1"];
                    if (string.IsNullOrEmpty(path))
                        path = DeriveInstallerPath((string)lib["name"]);
                    if (string.IsNullOrEmpty(path)) continue;
                    if (string.IsNullOrEmpty(url))
                        url = "https://maven.neoforged.net/releases/" + path;
                    if (!items.ContainsKey(path))
                        items[path] = new[] { url, path, sha1 ?? "" };
                }
            };

            if (!string.IsNullOrEmpty(versionJson))
                collect(JObject.Parse(versionJson)["libraries"] as JArray);
            if (!string.IsNullOrEmpty(profileJson))
                collect(JObject.Parse(profileJson)["libraries"] as JArray);

            if (items.Count == 0) return;

            progress?.Report($"预下载 {kind} 安装依赖（镜像链路）共 {items.Count} 个...");
            var failed = new List<string>();
            var gate = new object();
            var done = 0;
            var list = items.Values.ToList();
            using (var sem = new SemaphoreSlim(Math.Max(1, _downloader.MaxParallelFiles)))
            {
                var tasks = list.Select(async it =>
                {
                    await sem.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        var dest = Path.Combine(_options.LibrariesDir, it[1].Replace('/', Path.DirectorySeparatorChar));
                        await _downloader.DownloadAsync(it[0], dest, it[2], ct).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        lock (gate) failed.Add(it[1] + ": " + ex.Message);
                    }
                    finally
                    {
                        sem.Release();
                        int n2;
                        lock (gate) n2 = ++done;
                        if (n2 % 10 == 0 || n2 == list.Count)
                            progress?.Report($"安装依赖 [{n2}/{list.Count}]");
                    }
                }).ToList();
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            if (failed.Count > 0)
                throw new IOException($"{kind} 安装依赖下载失败 {failed.Count} 个: " + string.Join("; ", failed.Take(5)));
        }

        /// <summary>从 maven 坐标（支持 @扩展名 与 classifier）推导库文件相对路径。</summary>
        private static string DeriveInstallerPath(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var coord = name.Trim();
            var ext = "jar";
            var at = coord.IndexOf('@');
            if (at >= 0)
            {
                ext = coord.Substring(at + 1);
                coord = coord.Substring(0, at);
            }
            if (!MavenArtifact.TryParse(coord, out var a)) return null;
            return a.BasePath(ext);
        }
    }
}