using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Oxygen.Bedrock
{
    /// <summary>
    /// 加载器部署（LeviLamina / BLoader），带事务式安装：
    /// 部署前把游戏根目录的文件备份到 &lt;bedrock&gt;/backup/&lt;版本-时间&gt;，
    /// 失败时恢复被覆盖的文件、删除新产生的文件（mods / config 等用户数据目录不在备份范围内，因此不会被破坏）。
    /// 只对隔离版（解包便携版）生效；商店 UWP 版由系统管控，不做注入。
    /// </summary>
    public class BedrockLoaderManager
    {
        /// <summary>lip 的默认下载候选（核心内置，可用配置 bedrockLipUrl 覆盖）。</summary>
        public static readonly string[] DefaultLipUrls = BedrockManifestDefaults.LipUrls;

        private const string LeviLaminaPackage = BedrockManifestDefaults.LeviLaminaPackage;
        private const string BLoaderPackage = BedrockManifestDefaults.BLoaderPackage;

        private readonly string _rootDir;
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public BedrockLoaderManager(string rootDir, LauncherOptions options, Downloader downloader)
        {
            if (string.IsNullOrWhiteSpace(rootDir)) throw new ArgumentException("根目录为空", nameof(rootDir));
            _rootDir = rootDir;
            _options = options;
            _downloader = downloader;
        }

        public string ToolsDir => Path.Combine(_rootDir, "tools");
        public string BackupRoot => Path.Combine(_rootDir, "backup");
        public string CacheDir => Path.Combine(_rootDir, "cache");

        /// <summary>部署加载器到指定隔离版目录。</summary>
        public BedrockLoaderResult Deploy(BedrockVersion version, BedrockLoaderOptions options,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            if (version == null) throw new ArgumentNullException(nameof(version));
            options = options ?? new BedrockLoaderOptions();
            if (options.Kind == BedrockLoaderKind.None)
                return new BedrockLoaderResult { Kind = BedrockLoaderKind.None, Deployed = false, Message = "未指定加载器" };

            if (version.FromStore)
                throw new IOException("商店 UWP 版由 Windows 运行时管控，不支持加载器注入；请使用隔离版（bedrock install-package）");
            if (string.IsNullOrEmpty(version.InstallDirectory) || !Directory.Exists(version.InstallDirectory))
                throw new IOException("版本目录不存在：" + version.InstallDirectory);

            Validate(version.InstallDirectory);

            // 先把外部依赖准备好（下载/解压工具包），再开事务，避免准备失败留下无意义的备份
            string lipPath = null;
            string bloaderZip = null;
            if (options.Kind == BedrockLoaderKind.LeviLamina)
            {
                lipPath = EnsureLip(options, progress, ct);
            }
            else
            {
                // BLoader 优先走核心内置 zip；没有 zip 来源时同样用 lip 安装（用户无需提供地址）
                bloaderZip = PrepareBLoaderPackage(options, progress, ct);
                if (bloaderZip == null) lipPath = EnsureLip(options, progress, ct);
            }

            var backupDir = Path.Combine(BackupRoot,
                Util.SafeFileName(version.Version ?? "unknown") + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var tx = new BedrockFileTransaction(version.InstallDirectory, backupDir);
            var result = new BedrockLoaderResult { Kind = options.Kind, BackupDirectory = backupDir };
            try
            {
                switch (options.Kind)
                {
                    case BedrockLoaderKind.LeviLamina:
                        RunLipInstall(lipPath, LeviLaminaPackage, version.InstallDirectory, options, progress);
                        result.Message = "LeviLamina 部署完成";
                        break;
                    case BedrockLoaderKind.BLoader:
                        if (bloaderZip != null)
                            ExtractBLoader(bloaderZip, version.InstallDirectory, progress);
                        else
                            RunLipInstall(lipPath, BLoaderPackage, version.InstallDirectory, options, progress);
                        result.Message = "BLoader 部署完成";
                        break;
                    default:
                        throw new IOException("不支持的加载器：" + options.Kind);
                }

                tx.Commit();
                result.Deployed = true;
                result.LaunchExecutable = FindLoaderExecutable(version.InstallDirectory)
                                         ?? BedrockVersionProvider.FindExecutable(version.InstallDirectory);
                result.ChangedFiles = tx.CreatedFiles;
                progress?.Report(result.Message);
                return result;
            }
            catch (Exception ex)
            {
                try { tx.Rollback(); } catch { }
                throw new IOException("加载器部署失败，已回滚：" + ex.Message, ex);
            }
        }

        private static void Validate(string gameDir)
        {
            if (BedrockVersionProvider.FindExecutable(gameDir) == null)
                throw new IOException("目录中没有 Minecraft.Windows.exe：" + gameDir);
            try
            {
                var probe = Path.Combine(gameDir, ".oxygen-write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch (Exception ex)
            {
                throw new IOException("游戏目录不可写，无法部署加载器：" + ex.Message, ex);
            }
        }

        private static void RunLipInstall(string lip, string package, string gameDir, BedrockLoaderOptions options,
            IProgress<string> progress)
        {
            var target = options.Version != null && options.Version != "latest"
                ? package + "#" + options.Version.Trim()
                : package;

            progress?.Report("lip install " + target + " …");
            var exit = RunTool(lip, "install \"" + target + "\" -y", gameDir, 10 * 60 * 1000, out var output);
            if (exit != 0)
                throw new IOException("lip install 失败（退出码 " + exit + "）：\n" + Tail(output));
        }

        private string EnsureLip(BedrockLoaderOptions options, IProgress<string> progress, CancellationToken ct)
        {
            var lipPath = Path.Combine(ToolsDir, "lip.exe");
            if (File.Exists(lipPath)) return lipPath;

            if (!options.AllowNetwork)
                throw new IOException("缺少 lip.exe。请把它放到 " + lipPath + "，或允许联网自动下载");

            var urls = new List<string>();
            if (!string.IsNullOrWhiteSpace(options.LipUrl)) urls.Add(options.LipUrl);
            if (_options?.Config != null && !string.IsNullOrWhiteSpace(_options.Config.BedrockLipUrl))
                urls.Add(_options.Config.BedrockLipUrl);
            urls.AddRange(DefaultLipUrls);

            Util.EnsureDirectory(ToolsDir);
            var zip = Path.Combine(CacheDir, "lip-" + Guid.NewGuid().ToString("N") + ".zip");
            Util.EnsureDirectory(CacheDir);

            Exception last = null;
            foreach (var url in urls.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    progress?.Report("下载 lip: " + url);
                    _downloader.DownloadAsync(url, zip, null, ct).GetAwaiter().GetResult();
                    break;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }
            if (!File.Exists(zip))
                throw new IOException("lip 下载失败：" + (last != null ? last.Message : "没有可用地址"));

            try
            {
                using (var archive = ZipFile.OpenRead(zip))
                {
                    var entry = archive.Entries.FirstOrDefault(e =>
                                    string.Equals(e.Name, "lip.exe", StringComparison.OrdinalIgnoreCase))
                                ?? archive.Entries.FirstOrDefault(e =>
                                    e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                    if (entry == null)
                        throw new IOException("lip 压缩包中没有可执行文件");
                    entry.ExtractToFile(lipPath, true);
                }
            }
            finally
            {
                try { File.Delete(zip); } catch { }
            }
            progress?.Report("lip 已就绪: " + lipPath);
            return lipPath;
        }

        /// <summary>
        /// 准备 BLoader 的 zip 包。地址全部由核心提供（BLoaderUrl → 配置 → 内置候选），用户不需要填写。
        /// 没有任何 zip 来源时返回 null，调用方改用 lip 安装。
        /// </summary>
        private string PrepareBLoaderPackage(BedrockLoaderOptions options, IProgress<string> progress, CancellationToken ct)
        {
            var urls = new List<string>();
            if (!string.IsNullOrWhiteSpace(options.BLoaderUrl)) urls.Add(options.BLoaderUrl);
            if (_options?.Config != null && !string.IsNullOrWhiteSpace(_options.Config.BedrockBLoaderUrl))
                urls.Add(_options.Config.BedrockBLoaderUrl);
            urls.AddRange(BedrockManifestDefaults.BLoaderUrls);

            if (urls.Count == 0) return null;
            if (!options.AllowNetwork && !urls.Any(File.Exists)) return null;

            Util.EnsureDirectory(CacheDir);
            Exception last = null;
            foreach (var url in urls.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var zip = Path.Combine(CacheDir, "bloader-" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    if (File.Exists(url)) File.Copy(url, zip, true);
                    else
                    {
                        progress?.Report("下载 BLoader: " + url);
                        _downloader.DownloadAsync(url, zip, null, ct).GetAwaiter().GetResult();
                    }
                    return zip;
                }
                catch (Exception ex)
                {
                    last = ex;
                    try { if (File.Exists(zip)) File.Delete(zip); } catch { }
                }
            }

            if (!options.AllowNetwork) return null;
            throw new IOException("BLoader 安装包下载失败：" + (last != null ? last.Message : "没有可用地址"));
        }

        private static void ExtractBLoader(string zip, string gameDir, IProgress<string> progress)
        {
            try
            {
                progress?.Report("解包 BLoader 到游戏目录…");
                using (var archive = ZipFile.OpenRead(zip))
                {
                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        var dest = Path.Combine(gameDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                        Util.EnsureDirectory(Path.GetDirectoryName(dest));
                        entry.ExtractToFile(dest, true);
                    }
                }
            }
            finally
            {
                try { File.Delete(zip); } catch { }
            }
        }

        private static string FindLoaderExecutable(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            foreach (var name in new[] { "bedrock_server_mod.exe", "bedrock_server.exe" })
            {
                var path = Path.Combine(dir, name);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        private static int RunTool(string exe, string args, string workDir, int timeoutMs, out string output)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                WorkingDirectory = workDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (var p = Process.Start(psi))
            {
                if (p == null) throw new IOException("无法启动：" + exe);
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    output = "执行超时（" + timeoutMs + "ms）";
                    return -1;
                }
                output = (stdout.GetAwaiter().GetResult() + "\n" + stderr.GetAwaiter().GetResult()).Trim();
                return p.ExitCode;
            }
        }

        private static string Tail(string text, int lines = 12)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var arr = text.Split('\n');
            return string.Join("\n", arr.Skip(Math.Max(0, arr.Length - lines)));
        }
    }

    /// <summary>
    /// 根目录文件事务：安装前备份根目录文件，失败时恢复并删除新增文件。
    /// 只处理游戏根目录（exe/dll/json 等加载器会改动的文件），
    /// mods / config / resource_packs 等目录完全不参与，保证用户数据安全。
    /// </summary>
    internal class BedrockFileTransaction
    {
        private readonly string _root;
        private readonly string _backupDir;
        private readonly HashSet<string> _before = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _created = new List<string>();
        private bool _finished;

        public BedrockFileTransaction(string root, string backupDir)
        {
            _root = root;
            _backupDir = backupDir;
            Util.EnsureDirectory(_backupDir);
            foreach (var file in Directory.GetFiles(root))
            {
                var name = Path.GetFileName(file);
                _before.Add(name);
                File.Copy(file, Path.Combine(_backupDir, name), true);
            }
        }

        public string BackupDirectory => _backupDir;
        public List<string> CreatedFiles => _created;

        /// <summary>恢复备份并删除安装过程中新增的根目录文件。</summary>
        public void Rollback()
        {
            if (_finished) return;
            _finished = true;

            foreach (var name in _before)
            {
                var backup = Path.Combine(_backupDir, name);
                if (!File.Exists(backup)) continue;
                try { File.Copy(backup, Path.Combine(_root, name), true); } catch { }
            }

            foreach (var file in Directory.GetFiles(_root))
            {
                var name = Path.GetFileName(file);
                if (_before.Contains(name)) continue;
                try { File.Delete(file); _created.Add(name); } catch { }
            }
        }

        /// <summary>提交：保留本次备份，清理同版本旧备份（最多保留 3 份）。</summary>
        public void Commit()
        {
            _finished = true;
            try
            {
                var parent = Path.GetDirectoryName(_backupDir);
                if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return;
                var version = Path.GetFileName(_backupDir).Split('-')[0];
                var old = Directory.GetDirectories(parent, version + "-*")
                    .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                    .Skip(3)
                    .ToList();
                foreach (var dir in old)
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
            }
            catch { }
        }
    }
}