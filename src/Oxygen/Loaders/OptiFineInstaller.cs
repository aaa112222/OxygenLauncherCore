using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Oxygen.Loaders
{
    /// <summary>
    /// OptiFine（光影/性能加载器）：下载官方安装器并以官方安装器
    /// 自动安装出独立的可启动版本，而不是简单丢进 mods 目录。
    /// 官方安装器（optifine.Installer）无视命令行参数，目标目录硬编码由
    /// APPDATA 环境变量 + ".minecraft" 决定，因此通过“临时目录 + 目录联接”
    /// 把安装产物直接写入用户指定的 Minecraft 目录。
    /// </summary>
    public class OptiFineInstaller
    {
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public OptiFineInstaller(LauncherOptions options, Downloader downloader)
        {
            _options = options;
            _downloader = downloader;
        }

        /// <summary>按标准命名构造下载地址（type 形如 HD_U_I5）。</summary>
        public static string BuildUrl(string mcVersion, string type)
        {
            return $"https://optifine.net/adloadx?f=OptiFine_{mcVersion}_{type}.jar";
        }

        /// <summary>下载 OptiFine 安装器并运行，返回可启动的版本 id。type 为空时自动挑选最新稳定版。</summary>
        public async Task<string> InstallAsync(string mcVersion, string type, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrEmpty(mcVersion)) throw new ArgumentNullException(nameof(mcVersion), "OptiFine 需要指定 Minecraft 版本");

            var resolved = await ResolveVersionAsync(mcVersion, type, progress, ct).ConfigureAwait(false);
            var typeName = resolved[0];
            var patch = resolved[1];

            var tmpDir = Path.Combine(Path.GetTempPath(), "oxygen-installer-optifine");
            Util.EnsureDirectory(tmpDir);
            var fullType = string.IsNullOrEmpty(patch) ? typeName : typeName + "_" + patch;
            var fileName = $"OptiFine_{mcVersion}_{fullType}.jar";
            var installerJar = Path.Combine(tmpDir, fileName);

            progress?.Report("下载 OptiFine 安装器: " + fileName);
            if (File.Exists(installerJar)) File.Delete(installerJar);

            Exception lastError = null;
            if (!string.IsNullOrEmpty(patch))
            {
                var mirrorUrl = $"https://bmclapi2.bangbang93.com/optifine/{mcVersion}/{typeName}/{patch}";
                try
                {
                    await _downloader.DownloadAsync(mirrorUrl, installerJar, null, ct).ConfigureAwait(false);
                    EnsureValidJar(installerJar);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    try { if (File.Exists(installerJar)) File.Delete(installerJar); } catch { }
                }
            }

            if (!File.Exists(installerJar))
            {
                progress?.Report("获取 OptiFine 下载页...");
                var html = await _downloader.GetStringAsync(BuildUrl(mcVersion, fullType), ct).ConfigureAwait(false);
                var directUrl = ExtractDirectUrl(html);
                if (directUrl == null)
                    throw new InvalidOperationException("无法解析 OptiFine 下载地址，请检查 mcVersion/type 是否有效", lastError);
                await _downloader.DownloadAsync(directUrl, installerJar, null, ct).ConfigureAwait(false);
                EnsureValidJar(installerJar);
            }

            // 官方安装器会读取基础版本并复制，必须先安装对应原版
            var baseVersionJson = Path.Combine(_options.VersionsDir, mcVersion, mcVersion + ".json");
            if (!File.Exists(baseVersionJson))
                throw new InvalidOperationException($"未找到基础版本 {mcVersion}，请先安装原版 Minecraft");

            var java = ResolveJavaExe(mcVersion);
            var before = Directory.Exists(_options.VersionsDir)
                ? Directory.GetDirectories(_options.VersionsDir).Select(d => Path.GetFileName(d)).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 临时目录 + 联接：让安装器把 {APPDATA}\.minecraft 落到目标目录
            var tempParent = Path.Combine(Path.GetTempPath(), "oxygen-of-" + Guid.NewGuid().ToString("N"));
            var link = Path.Combine(tempParent, ".minecraft");
            var target = Path.GetFullPath(_options.MinecraftDirectory);
            Util.EnsureDirectory(target);
            Util.EnsureDirectory(tempParent);
            CreateJunction(link, target);

            try
            {
                progress?.Report("运行 OptiFine 官方安装器...");
                await Task.Run(() => RunInstaller(installerJar, java, tempParent, before, progress, ct), ct).ConfigureAwait(false);
            }
            finally
            {
                RemoveJunction(link);
                try { Directory.Delete(tempParent, false); } catch { /* 忽略清理失败 */ }
            }

            var after = Directory.GetDirectories(_options.VersionsDir).Select(d => Path.GetFileName(d)).ToList();
            var newDirs = after.Where(d => !before.Contains(d)).ToList();
            var versionId = newDirs.FirstOrDefault(d => d.IndexOf("optifine", StringComparison.OrdinalIgnoreCase) >= 0)
                            ?? newDirs.OrderByDescending(d => Directory.GetLastWriteTime(Path.Combine(_options.VersionsDir, d))).FirstOrDefault();

            if (string.IsNullOrEmpty(versionId))
                versionId = $"{mcVersion}-OptiFine_{fullType}";

            progress?.Report("OptiFine 安装完成，版本 id: " + versionId);
            return versionId;
        }

        /// <summary>运行官方安装器，轮询完成/失败信号，必要时终止残留进程。</summary>
        private void RunInstaller(string installerJar, string java, string apdataDir, HashSet<string> before, IProgress<string> progress, CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = java,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.Arguments = Util.BuildArgs(new[] { "-cp", installerJar, "optifine.Installer" });
            psi.EnvironmentVariables["APPDATA"] = apdataDir;

            using (var proc = new Process { StartInfo = psi, EnableRaisingEvents = true })
            {
                var stdout = new StringBuilder();
                var stderr = new StringBuilder();
                proc.OutputDataReceived += (s, e) => { if (e.Data != null) { lock (stdout) stdout.AppendLine(e.Data); progress?.Report(e.Data); } };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) { lock (stderr) stderr.AppendLine(e.Data); progress?.Report(e.Data); } };
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                var deadline = DateTime.UtcNow.AddMinutes(8);
                string errorLine = null;
                bool exited = false;
                bool completed = false;

                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (proc.WaitForExit(500)) { exited = true; break; }

                    string err;
                    lock (stderr) err = stderr.ToString();
                    if (IsErrorOutput(err))
                    {
                        errorLine = LastNonEmptyLine(err);
                        TryKill(proc);
                        break;
                    }

                    if (IsInstalled(before))
                    {
                        completed = true;
                        TryKill(proc);
                        break;
                    }

                    if (DateTime.UtcNow >= deadline)
                    {
                        TryKill(proc);
                        throw new InvalidOperationException("OptiFine 安装超时");
                    }
                }

                if (errorLine != null)
                    throw new InvalidOperationException("OptiFine 安装失败: " + errorLine);

                if (exited)
                {
                    if (proc.ExitCode != 0)
                        throw new InvalidOperationException("OptiFine 安装器退出码 " + proc.ExitCode);
                    if (!IsInstalled(before))
                        throw new InvalidOperationException("OptiFine 未产生安装结果，请检查 mcVersion/type 是否正确");
                }
                else if (!completed)
                {
                    throw new InvalidOperationException("OptiFine 安装未完成");
                }
            }
        }

        /// <summary>安装完成信号：版本目录内出现同时包含 optifine 与 launchwrapper 的 json。</summary>
        private bool IsInstalled(HashSet<string> before)
        {
            if (!Directory.Exists(_options.VersionsDir)) return false;
            foreach (var dir in Directory.GetDirectories(_options.VersionsDir))
            {
                var name = Path.GetFileName(dir);
                if (before.Contains(name)) continue;
                var json = Path.Combine(dir, name + ".json");
                if (!File.Exists(json)) continue;
                try
                {
                    var text = File.ReadAllText(json);
                    if (text.IndexOf("optifine", StringComparison.OrdinalIgnoreCase) >= 0
                        && text.IndexOf("launchwrapper", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
                catch { /* 读取中，稍后重试 */ }
            }
            return false;
        }

        private static bool IsErrorOutput(string stderr)
        {
            return stderr.IndexOf("Exception", StringComparison.Ordinal) >= 0
                || stderr.IndexOf("Caused by", StringComparison.Ordinal) >= 0
                || stderr.IndexOf("\tat optifine.", StringComparison.Ordinal) >= 0;
        }

        private static string LastNonEmptyLine(string s)
        {
            var lines = (s ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return lines.Length > 0 ? lines[lines.Length - 1].Trim() : "未知错误";
        }

        private static void TryKill(Process proc)
        {
            try { if (!proc.HasExited) proc.Kill(); } catch { /* 忽略 */ }
        }

        private string ResolveJavaExe(string mcVersion)
        {
            return JavaResolver.ToConsoleJava(JavaResolver.FindForMc(_options, mcVersion));
        }

        /// <summary>创建目录联接（junction），无需管理员权限。</summary>
        private static void CreateJunction(string link, string target)
        {
            var psi = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi))
            {
                p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit();
            }
            if (!Directory.Exists(link))
                throw new InvalidOperationException("无法创建目录联接: " + link);
        }

        /// <summary>删除目录联接（仅删除联接，不触碰目标内容）。</summary>
        private static void RemoveJunction(string link)
        {
            try
            {
                if (!Directory.Exists(link)) return;
                var psi = new ProcessStartInfo("cmd.exe", "/c rmdir \"" + link + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit();
                }
            }
            catch { /* 忽略清理失败 */ }
        }

        /// <summary>查询指定 Minecraft 版本的 OptiFine 版本列表，返回 {type, patch, filename}。</summary>
        public async Task<List<string[]>> QueryVersionsAsync(string mcVersion, CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrEmpty(mcVersion)) throw new ArgumentNullException(nameof(mcVersion));
            var json = await _downloader.GetStringAsync("https://bmclapi2.bangbang93.com/optifine/" + mcVersion, ct).ConfigureAwait(false);
            var arr = JArray.Parse(json);
            var result = new List<string[]>();
            foreach (var token in arr)
            {
                var type = (string)token["type"];
                var patch = (string)token["patch"];
                var file = (string)token["filename"];
                if (string.IsNullOrEmpty(type) || string.IsNullOrEmpty(patch)) continue;
                result.Add(new[] { type, patch, file ?? "" });
            }
            return result;
        }

        /// <summary>解析要安装的版本：type 为空取最新稳定版，type 可带 patch（如 HD_U_I5）。返回 {type, patch}。</summary>
        private async Task<string[]> ResolveVersionAsync(string mcVersion, string type, IProgress<string> progress, CancellationToken ct)
        {
            var list = await QueryVersionsAsync(mcVersion, ct).ConfigureAwait(false);
            if (list.Count == 0)
                throw new InvalidOperationException($"OptiFine 没有适用于 {mcVersion} 的版本");

            var wantType = (type ?? "").Trim();
            var wantPatch = (string)null;
            var m = Regex.Match(wantType, @"^(.+)_([A-Za-z]+\d+)$");
            if (m.Success)
            {
                wantType = m.Groups[1].Value;
                wantPatch = m.Groups[2].Value;
            }

            IEnumerable<string[]> candidates = list;
            if (!string.IsNullOrEmpty(wantType))
                candidates = candidates.Where(v => string.Equals(v[0], wantType, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(wantPatch))
                candidates = candidates.Where(v => string.Equals(v[1], wantPatch, StringComparison.OrdinalIgnoreCase));

            var chosen = candidates
                .OrderByDescending(v => PatchRank(v[1]))
                .FirstOrDefault();

            if (chosen == null && !string.IsNullOrEmpty(wantPatch))
            {
                progress?.Report($"未找到 OptiFine {mcVersion}/{wantType}/{wantPatch}，改用该系列最新稳定版");
                chosen = list.Where(v => string.IsNullOrEmpty(wantType) || string.Equals(v[0], wantType, StringComparison.OrdinalIgnoreCase))
                             .OrderByDescending(v => PatchRank(v[1]))
                             .FirstOrDefault();
            }
            if (chosen == null)
                throw new InvalidOperationException($"OptiFine 没有适用于 {mcVersion} 的版本");

            progress?.Report($"OptiFine 版本: {mcVersion} / {chosen[0]} / {chosen[1]}");
            return new[] { chosen[0], chosen[1] };
        }

        /// <summary>版本号排序权重（字母 + 数字），预发布（pre）为最低。</summary>
        private static long PatchRank(string patch)
        {
            if (string.IsNullOrEmpty(patch)) return -1;
            var m = Regex.Match(patch, @"^([A-Za-z]+)(\d*)$");
            if (!m.Success) return -1;
            var letters = m.Groups[1].Value;
            if (letters.Equals("pre", StringComparison.OrdinalIgnoreCase)) return -1;
            int num;
            int.TryParse(m.Groups[2].Value, out num);
            long rank = 0;
            foreach (var c in letters.ToUpperInvariant())
                rank = rank * 26 + (c - 'A' + 1);
            return rank * 10000 + num;
        }

        /// <summary>从 OptiFine 广告下载页解析出直链（downloadx?...&x=...）。</summary>
        private static string ExtractDirectUrl(string html)
        {
            var m = Regex.Match(html ?? "", @"downloadx\?f=([^&'""\s]+)&x=([a-f0-9]+)");
            if (!m.Success) return null;
            return "https://optifine.net/downloadx?f=" + m.Groups[1].Value + "&x=" + m.Groups[2].Value;
        }

        /// <summary>校验下载产物确为 JAR（防止被重定向到网页）。</summary>
        private static void EnsureValidJar(string path)
        {
            var head = new byte[4];
            using (var fs = File.OpenRead(path))
            {
                int read = fs.Read(head, 0, 4);
                if (read < 4 || head[0] != 0x50 || head[1] != 0x4B || head[2] != 0x03 || head[3] != 0x04)
                    throw new InvalidOperationException("下载的 OptiFine 文件不是有效 JAR");
            }
        }
    }
}