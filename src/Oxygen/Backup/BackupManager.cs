using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace Oxygen.Backup
{
    /// <summary>一个已存在的备份文件。</summary>
    public class BackupEntry
    {
        public string FilePath { get; set; }
        public string Kind { get; set; }
        public string Version { get; set; }
        public DateTime Created { get; set; }
        public long Size { get; set; }
        public List<string> Names { get; set; } = new List<string>();
        public bool IncludeVersionSettings { get; set; }
        public string Base { get; set; }
        public int FileCount { get; set; }

        public string FileName { get { return Path.GetFileName(FilePath); } }

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.Append(Kind == "game" ? "[游戏备份] " : "[世界备份] ");
            sb.Append(FileName);
            sb.Append("  版本 ").Append(Version ?? "?");
            sb.Append("  ").Append(Created == default(DateTime) ? "?" : Created.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            sb.Append("  ").Append((Size / 1048576.0).ToString("F1")).Append(" MB");
            if (Names.Count > 0) sb.Append("  ").Append(string.Join("、", Names));
            if (IncludeVersionSettings) sb.Append("  [含版本设置]");
            if (!string.IsNullOrEmpty(Base)) sb.Append("  [增量: 基于 ").Append(Base).Append("]");
            return sb.ToString();
        }
    }

    /// <summary>备份创建结果（含用于提示用户的名称）。</summary>
    public class BackupResult
    {
        public string FilePath { get; set; }
        public string Kind { get; set; }
        public string Version { get; set; }
        public List<string> Names { get; set; } = new List<string>();
        public long Size { get; set; }
        public string RotatedFrom { get; set; }
        public string Base { get; set; }
        public int FileCount { get; set; }
        public int SkippedCount { get; set; }

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.Append(Kind == "game" ? "已备份游戏" : "已备份世界");
            sb.Append(": ").Append(string.Join("、", Names));
            sb.Append("  版本 ").Append(Version ?? "?");
            sb.Append(" → ").Append(FilePath);
            if (!string.IsNullOrEmpty(Base))
                sb.Append("（增量备份，基于 ").Append(Base).Append("，跳过 ").Append(SkippedCount).Append(" 个未变化文件）");
            if (!string.IsNullOrEmpty(RotatedFrom))
                sb.Append("（原备份已轮转为 ").Append(RotatedFrom).Append("）");
            return sb.ToString();
        }
    }

    /// <summary>恢复结果。</summary>
    public class RestoreResult
    {
        public string Kind { get; set; }
        public string Destination { get; set; }
        public List<string> Restored { get; set; } = new List<string>();
        public List<string> Renamed { get; set; } = new List<string>();

        public string ToText()
        {
            var sb = new StringBuilder();
            if (Kind == "game")
                sb.Append("已恢复游戏备份: ").Append(string.Join("、", Restored));
            else if (Kind == "world")
                sb.Append("已恢复世界备份: ").Append(string.Join("、", Restored));
            else
                sb.Append("已恢复 ").Append(Restored.Count).Append(" 项");
            sb.Append(" → ").Append(Destination);
            if (Renamed.Count > 0)
                sb.Append(Environment.NewLine).Append("为避免覆盖，以下项已改名为 .backup 形式: ")
                  .Append(string.Join("、", Renamed));
            return sb.ToString();
        }
    }

    /// <summary>
    /// 存档/游戏目录备份管理。
    /// 目录约定：&lt;gameDir&gt;/Oxygen/backup/world/&lt;版本&gt;/saves.zip
    ///          &lt;gameDir&gt;/Oxygen/backup/game/&lt;版本&gt;/game.zip
    /// 命名规则：任何需要保留旧文件/旧目录的场景都使用 (原名).backup{N}，绝不原地替换。
    /// </summary>
    public class BackupManager
    {
        public const string ManifestName = "oxygen-backup.json";
        public const string VersionSettingsPrefix = "__version_settings__/";

        private readonly LauncherOptions _options;

        public BackupManager(LauncherOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public string RootFor(string gameDir)
        {
            return Path.Combine(gameDir ?? "", "Oxygen", "backup");
        }

        public string WorldBackupDir(string gameDir, string versionId)
        {
            return Path.Combine(RootFor(gameDir), "world", Util.SafeFileName(string.IsNullOrEmpty(versionId) ? "unknown" : versionId));
        }

        public string GameBackupDir(string gameDir, string versionId)
        {
            return Path.Combine(RootFor(gameDir), "game", Util.SafeFileName(string.IsNullOrEmpty(versionId) ? "unknown" : versionId));
        }

        /// <summary>
        /// 备份世界：把 &lt;gameDir&gt;/saves 下的世界目录打包到
        /// &lt;gameDir&gt;/Oxygen/backup/world/&lt;版本&gt;/saves.zip。
        /// 若已存在同名备份，先轮转为 saves.backup{N}.zip。
        /// </summary>
        public BackupResult CreateWorldBackup(string gameDir, string versionId, IEnumerable<string> worlds = null,
            IProgress<string> progress = null)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) throw new ArgumentException("必须指定游戏目录", nameof(gameDir));
            var savesDir = Path.Combine(gameDir, "saves");
            if (!Directory.Exists(savesDir)) throw new InvalidOperationException("没有可备份的世界目录: " + savesDir);

            var candidates = (worlds ?? Directory.GetDirectories(savesDir).Select(Path.GetFileName)).Where(w => !string.IsNullOrWhiteSpace(w)).ToList();
            var existing = new List<string>();
            foreach (var w in candidates)
                if (Directory.Exists(Path.Combine(savesDir, w))) existing.Add(w);
            if (existing.Count == 0) throw new InvalidOperationException("saves 目录下没有世界可备份");

            var dir = WorldBackupDir(gameDir, versionId);
            Util.EnsureDirectory(dir);
            var target = Path.Combine(dir, "saves.zip");
            var rotated = RotateExisting(target);
            var known = rotated != null ? ReadChainFiles(rotated) : null;

            progress?.Report("正在打包世界: " + string.Join("、", existing));
            var included = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var skipped = 0;
            using (var zip = ZipFile.Open(target, ZipArchiveMode.Create))
            {
                foreach (var world in existing)
                {
                    var worldDir = Path.Combine(savesDir, world);
                    skipped += AddDirectoryIncremental(zip, worldDir, "saves/" + world + "/", known, included, progress);
                }
                WriteManifest(zip, new BackupManifest
                {
                    Kind = "world",
                    Version = versionId,
                    Created = DateTime.UtcNow,
                    Names = existing,
                    IncludeVersionSettings = false,
                    Base = rotated != null ? Path.GetFileName(rotated) : null,
                    Files = included
                });
            }

            var size = new FileInfo(target).Length;
            return new BackupResult
            {
                FilePath = target,
                Kind = "world",
                Version = versionId,
                Names = existing,
                Size = size,
                RotatedFrom = rotated,
                Base = rotated != null ? Path.GetFileName(rotated) : null,
                FileCount = included.Count,
                SkippedCount = skipped
            };
        }

        /// <summary>
        /// 备份整个游戏目录到 &lt;gameDir&gt;/Oxygen/backup/game/&lt;版本&gt;/game.zip。
        /// includeVersionSettings 为 true 时，额外把版本 JSON / instance.json / 全局配置一并放进压缩包。
        /// </summary>
        public BackupResult CreateGameBackup(string gameDir, string versionId, bool includeVersionSettings = false,
            IProgress<string> progress = null)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) throw new ArgumentException("必须指定游戏目录", nameof(gameDir));
            if (!Directory.Exists(gameDir)) throw new InvalidOperationException("游戏目录不存在: " + gameDir);

            var dir = GameBackupDir(gameDir, versionId);
            Util.EnsureDirectory(dir);
            var target = Path.Combine(dir, "game.zip");
            var rotated = RotateExisting(target);
            var known = rotated != null ? ReadChainFiles(rotated) : null;

            var excluded = new[] { Path.Combine(gameDir, "Oxygen", "backup") };
            var name = string.IsNullOrEmpty(versionId) ? Path.GetFileName(gameDir.TrimEnd(Path.DirectorySeparatorChar)) : versionId;

            progress?.Report("正在打包游戏目录: " + gameDir);
            var included = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var skipped = 0;
            using (var zip = ZipFile.Open(target, ZipArchiveMode.Create))
            {
                skipped += AddDirectoryIncremental(zip, gameDir, "", known, included, progress, excluded);

                if (includeVersionSettings)
                {
                    skipped += AddVersionSettings(zip, gameDir, versionId, known, included);
                }

                WriteManifest(zip, new BackupManifest
                {
                    Kind = "game",
                    Version = versionId,
                    Created = DateTime.UtcNow,
                    Names = new List<string> { name },
                    IncludeVersionSettings = includeVersionSettings,
                    Base = rotated != null ? Path.GetFileName(rotated) : null,
                    Files = included
                });
            }

            var size = new FileInfo(target).Length;
            return new BackupResult
            {
                FilePath = target,
                Kind = "game",
                Version = versionId,
                Names = new List<string> { name },
                Size = size,
                RotatedFrom = rotated,
                Base = rotated != null ? Path.GetFileName(rotated) : null,
                FileCount = included.Count,
                SkippedCount = skipped
            };
        }

        /// <summary>列出某个游戏目录下的全部备份（世界 + 游戏）。</summary>
        public List<BackupEntry> ListBackups(string gameDir)
        {
            var result = new List<BackupEntry>();
            if (string.IsNullOrWhiteSpace(gameDir)) return result;
            var root = RootFor(gameDir);
            if (!Directory.Exists(root)) return result;

            foreach (var kind in new[] { "world", "game" })
            {
                var kindDir = Path.Combine(root, kind);
                if (!Directory.Exists(kindDir)) continue;
                foreach (var versionDir in Directory.GetDirectories(kindDir))
                {
                    foreach (var file in Directory.GetFiles(versionDir, "*.zip"))
                    {
                        var entry = new BackupEntry
                        {
                            FilePath = file,
                            Kind = kind,
                            Version = Path.GetFileName(versionDir),
                            Created = File.GetLastWriteTimeUtc(file),
                            Size = new FileInfo(file).Length
                        };
                        TryReadManifest(file, entry);
                        result.Add(entry);
                    }
                }
            }
            return result.OrderByDescending(b => b.Created).ToList();
        }

        /// <summary>删除备份文件（并清理空目录）。若该备份是其它增量备份的基础，则拒绝删除。</summary>
        public bool Delete(string zipPath)
        {
            string reason;
            return Delete(zipPath, out reason);
        }

        /// <summary>删除备份文件，失败时通过 reason 说明原因（如被其它增量备份依赖）。</summary>
        public bool Delete(string zipPath, out string reason)
        {
            reason = null;
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            {
                reason = "备份不存在";
                return false;
            }

            var fileName = Path.GetFileName(zipPath);
            var dir = Path.GetDirectoryName(zipPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                var dependents = Directory.GetFiles(dir, "*.zip")
                    .Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(zipPath), StringComparison.OrdinalIgnoreCase))
                    .Where(f =>
                    {
                        var m = ReadManifest(f);
                        return m != null && string.Equals(m.Base, fileName, StringComparison.OrdinalIgnoreCase);
                    })
                    .Select(Path.GetFileName)
                    .ToList();
                if (dependents.Count > 0)
                {
                    reason = "该备份是增量备份 " + string.Join("、", dependents) + " 的基础，请先删除依赖它的备份";
                    return false;
                }
            }

            try
            {
                File.Delete(zipPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && Directory.GetFiles(dir).Length == 0)
                    Directory.Delete(dir);
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 恢复世界备份：解压到 &lt;gameDir&gt;/saves。
        /// 目标世界已存在时，先把原世界改名为 &lt;世界名&gt;.backup{N}，再按原名解压恢复，绝不覆盖。
        /// </summary>
        public RestoreResult RestoreWorldBackup(string zipPath, string gameDir, IProgress<string> progress = null)
        {
            if (!File.Exists(zipPath)) throw new FileNotFoundException("备份不存在", zipPath);
            var savesDir = Path.Combine(gameDir, "saves");
            Util.EnsureDirectory(savesDir);

            var result = new RestoreResult { Kind = "world", Destination = savesDir };
            var chain = ExpandChain(zipPath);

            var worldNames = new List<string>();
            foreach (var path in chain)
            {
                using (var zip = ZipFile.OpenRead(path))
                {
                    foreach (var name in zip.Entries
                        .Select(e => e.FullName)
                        .Where(n => n.StartsWith("saves/", StringComparison.OrdinalIgnoreCase))
                        .Select(n => n.Substring("saves/".Length).Trim('/'))
                        .Where(n => n.Length > 0)
                        .Select(n => n.Split('/')[0])
                        .Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (!worldNames.Contains(name, StringComparer.OrdinalIgnoreCase)) worldNames.Add(name);
                    }
                }
            }

            var fallback = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in worldNames)
            {
                var target = Path.Combine(savesDir, w);
                if (!Directory.Exists(target) && !File.Exists(target)) continue;

                var renamed = w + ".backup" + NextSuffix(savesDir, w);
                var renamedPath = Path.Combine(savesDir, renamed);
                try
                {
                    if (Directory.Exists(target))
                        Directory.Move(target, renamedPath);
                    else
                        File.Move(target, renamedPath);
                    result.Renamed.Add(w + " → " + renamed);
                }
                catch (Exception ex)
                {
                    fallback[w] = renamed;
                    result.Renamed.Add(w + " → " + renamed + "（原世界被占用，备份将解压到该目录）");
                    progress?.Report("无法移动原世界 " + w + ": " + ex.Message);
                }
            }

            foreach (var path in chain)
            {
                using (var zip = ZipFile.OpenRead(path))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                        if (entry.FullName.Equals(ManifestName, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!entry.FullName.StartsWith("saves/", StringComparison.OrdinalIgnoreCase)) continue;

                        var rest = entry.FullName.Substring("saves/".Length);
                        var slash = rest.IndexOf('/');
                        if (slash <= 0) continue;
                        var world = rest.Substring(0, slash);
                        var relative = rest.Substring(slash + 1);

                        var mapped = fallback.ContainsKey(world) ? fallback[world] : world;
                        var dest = Path.Combine(savesDir, mapped, relative.Replace('/', Path.DirectorySeparatorChar));
                        Util.EnsureDirectory(Path.GetDirectoryName(dest));
                        entry.ExtractToFile(dest, true);
                        progress?.Report("恢复 " + entry.FullName);
                    }
                }
            }

            result.Restored = worldNames;
            if (result.Restored.Count == 0) result.Restored = ReadNamesFromManifest(zipPath);
            return result;
        }

        /// <summary>
        /// 恢复游戏备份：先把现有游戏目录改名为 &lt;原名&gt;.backup{N}，再把备份解压回原目录；
        /// 目录不存在时直接解压。备份文件位于该目录内时会先复制到临时目录，避免移动后失效。
        /// </summary>
        public RestoreResult RestoreGameBackup(string zipPath, string gameDir, IProgress<string> progress = null)
        {
            if (!File.Exists(zipPath)) throw new FileNotFoundException("备份不存在", zipPath);
            if (string.IsNullOrWhiteSpace(gameDir)) throw new ArgumentException("必须指定游戏目录", nameof(gameDir));

            gameDir = Path.GetFullPath(gameDir);
            var result = new RestoreResult { Kind = "game", Destination = gameDir };

            var chain = ExpandChain(zipPath);
            string tempDir = null;
            var insideGameDir = Path.GetFullPath(zipPath).StartsWith(
                gameDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
            if (insideGameDir)
            {
                tempDir = Path.Combine(Path.GetTempPath(), "oxygen-restore-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                foreach (var path in chain)
                    File.Copy(path, Path.Combine(tempDir, Path.GetFileName(path)), true);
                chain = chain.Select(p => Path.Combine(tempDir, Path.GetFileName(p))).ToList();
            }

            try
            {
                string extractRoot = gameDir;
                if (Directory.Exists(gameDir) && Directory.GetFileSystemEntries(gameDir).Length > 0)
                {
                    var parent = Path.GetDirectoryName(gameDir.TrimEnd(Path.DirectorySeparatorChar)) ?? gameDir;
                    var baseName = Path.GetFileName(gameDir.TrimEnd(Path.DirectorySeparatorChar));
                    var backupDir = Path.Combine(parent, baseName + ".backup" + NextSuffix(parent, baseName));
                    try
                    {
                        Directory.Move(gameDir, backupDir);
                        result.Renamed.Add(gameDir + " → " + backupDir);
                    }
                    catch (Exception ex)
                    {
                        // 无法移动（被占用）时退化为解压到 .backup 目录，至少不破坏现有目录
                        extractRoot = backupDir;
                        result.Renamed.Add(gameDir + " → " + backupDir + "（原目录被占用，备份解压到该目录）");
                        progress?.Report("无法移动游戏目录: " + ex.Message);
                    }
                }

                Util.EnsureDirectory(extractRoot);

                foreach (var path in chain)
                {
                    using (var zip = ZipFile.OpenRead(path))
                    {
                        foreach (var entry in zip.Entries)
                        {
                            if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                            if (entry.FullName.Equals(ManifestName, StringComparison.OrdinalIgnoreCase)) continue;

                            if (entry.FullName.StartsWith(VersionSettingsPrefix, StringComparison.OrdinalIgnoreCase))
                            {
                                RestoreVersionSetting(entry, entry.FullName.Substring(VersionSettingsPrefix.Length), gameDir);
                                continue;
                            }

                            var dest = Path.Combine(extractRoot, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                            Util.EnsureDirectory(Path.GetDirectoryName(dest));
                            entry.ExtractToFile(dest, true);
                            progress?.Report("恢复 " + entry.FullName);
                        }
                    }
                }

                result.Destination = extractRoot;
                result.Restored = ReadNamesFromManifest(chain[chain.Count - 1]);
                return result;
            }
            finally
            {
                if (tempDir != null)
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }
            }
        }

        private void RestoreVersionSetting(ZipArchiveEntry entry, string relative, string gameDir)
        {
            var minecraftRoot = _options.MinecraftDirectory;
            string dest;
            if (relative.StartsWith("instance.json", StringComparison.OrdinalIgnoreCase))
                dest = Path.Combine(gameDir, "instance.json");
            else if (relative.StartsWith("Oxygen/", StringComparison.OrdinalIgnoreCase))
                dest = Path.Combine(minecraftRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            else
                dest = Path.Combine(minecraftRoot, relative.Replace('/', Path.DirectorySeparatorChar));

            Util.EnsureDirectory(Path.GetDirectoryName(dest));
            if (File.Exists(dest))
            {
                var name = Path.GetFileName(dest);
                var stem = Path.GetFileNameWithoutExtension(name);
                var ext = Path.GetExtension(name);
                var dir = Path.GetDirectoryName(dest);
                var renamed = stem + ".backup" + NextSuffix(dir, stem) + ext;
                dest = Path.Combine(dir, renamed);
            }
            entry.ExtractToFile(dest, true);
        }

        private int AddVersionSettings(ZipArchive zip, string gameDir, string versionId,
            Dictionary<string, string> known, Dictionary<string, string> included)
        {
            var skipped = 0;
            var minecraftRoot = _options.MinecraftDirectory;
            if (!string.IsNullOrEmpty(versionId))
            {
                var versionJson = Path.Combine(minecraftRoot, "versions", versionId, versionId + ".json");
                if (File.Exists(versionJson))
                    skipped += AddFileIfChanged(zip, versionJson, VersionSettingsPrefix + "versions/" + versionId + "/" + versionId + ".json", known, included);
            }

            var instanceJson = Path.Combine(gameDir, "instance.json");
            if (File.Exists(instanceJson))
                skipped += AddFileIfChanged(zip, instanceJson, VersionSettingsPrefix + "instance.json", known, included);

            var configPath = Path.Combine(minecraftRoot, "Oxygen", "config.json");
            if (File.Exists(configPath))
                skipped += AddFileIfChanged(zip, configPath, VersionSettingsPrefix + "Oxygen/config.json", known, included);

            return skipped;
        }

        private int AddFileIfChanged(ZipArchive zip, string path, string entryName,
            Dictionary<string, string> known, Dictionary<string, string> included)
        {
            var hash = Sha1Of(path);
            string knownHash;
            if (known != null && known.TryGetValue(entryName, out knownHash) && knownHash == hash)
                return 1;
            AddFile(zip, path, entryName);
            included[entryName] = hash;
            return 0;
        }

        private static void AddFile(ZipArchive zip, string path, string entryName)
        {
            zip.CreateEntryFromFile(path, entryName, CompressionLevel.Optimal);
        }

        /// <summary>
        /// 增量打包目录：与上一次备份链的哈希表比对，内容未变化的文件跳过（不重复压缩），
        /// 只把变化的文件写入新压缩包，返回跳过的文件数。
        /// </summary>
        private int AddDirectoryIncremental(ZipArchive zip, string root, string prefix,
            Dictionary<string, string> known, Dictionary<string, string> included, IProgress<string> progress,
            string[] excludedAbsPaths = null)
        {
            var skipped = 0;
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                if (excludedAbsPaths != null && excludedAbsPaths.Any(e =>
                        file.StartsWith(e.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var relative = GetRelativePath(root, file);
                var entryName = prefix + relative;
                skipped += AddFileIfChanged(zip, file, entryName, known, included);
                if (progress != null) progress.Report("打包 " + entryName);
            }
            return skipped;
        }

        private static string Sha1Of(string file)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
            using (var stream = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static string GetRelativePath(string root, string file)
        {
            var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var fileFull = Path.GetFullPath(file);
            var rel = fileFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)
                ? fileFull.Substring(rootFull.Length)
                : Path.GetFileName(file);
            return rel.Replace(Path.DirectorySeparatorChar, '/');
        }

        private void WriteManifest(ZipArchive zip, BackupManifest manifest)
        {
            var entry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
            using (var stream = entry.Open())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }

        private void TryReadManifest(string zipPath, BackupEntry entry)
        {
            var manifest = ReadManifest(zipPath);
            if (manifest == null) return;
            entry.Names = manifest.Names ?? new List<string>();
            entry.IncludeVersionSettings = manifest.IncludeVersionSettings;
            entry.Base = manifest.Base;
            entry.FileCount = manifest.Files != null ? manifest.Files.Count : 0;
            if (manifest.Created != default(DateTime)) entry.Created = manifest.Created;
        }

        private BackupManifest ReadManifest(string zipPath)
        {
            try
            {
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    var manifestEntry = zip.GetEntry(ManifestName);
                    if (manifestEntry == null) return null;
                    using (var stream = manifestEntry.Open())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                        return JsonConvert.DeserializeObject<BackupManifest>(reader.ReadToEnd());
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 展开增量备份链（从最早的基准备份到当前备份），返回按顺序排列的 zip 路径。
        /// </summary>
        private List<string> ExpandChain(string zipPath)
        {
            var chain = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var current = Path.GetFullPath(zipPath);
            for (var depth = 0; depth < 32; depth++)
            {
                if (!File.Exists(current) || !seen.Add(current)) break;
                chain.Insert(0, current);

                var manifest = ReadManifest(current);
                var baseName = manifest == null ? null : manifest.Base;
                if (string.IsNullOrEmpty(baseName)) break;
                current = Path.Combine(Path.GetDirectoryName(current), baseName);
            }
            return chain;
        }

        /// <summary>把备份链上所有文件哈希合并成一张表（后面的覆盖前面的）。</summary>
        private Dictionary<string, string> ReadChainFiles(string zipPath)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in ExpandChain(zipPath))
            {
                var manifest = ReadManifest(path);
                if (manifest == null || manifest.Files == null) continue;
                foreach (var pair in manifest.Files) map[pair.Key] = pair.Value;
            }
            return map;
        }

        private List<string> ReadNamesFromManifest(string zipPath)
        {
            var entry = new BackupEntry();
            TryReadManifest(zipPath, entry);
            return entry.Names;
        }

        /// <summary>若文件已存在，轮转为 (原名).backup{N}.zip，返回新路径；否则返回 null。</summary>
        private static string RotateExisting(string target)
        {
            if (!File.Exists(target)) return null;
            var dir = Path.GetDirectoryName(target);
            var stem = Path.GetFileNameWithoutExtension(target);
            var ext = Path.GetExtension(target);
            var n = NextSuffix(dir, stem);
            var rotated = Path.Combine(dir, stem + ".backup" + n + ext);
            File.Move(target, rotated);
            return rotated;
        }

        /// <summary>计算下一个未被占用的 backup 序号（同时检查目录与文件）。</summary>
        private static int NextSuffix(string dir, string baseName)
        {
            var n = 1;
            while (true)
            {
                var candidate = baseName + ".backup" + n;
                var exists = Directory.Exists(Path.Combine(dir, candidate)) ||
                             File.Exists(Path.Combine(dir, candidate)) ||
                             File.Exists(Path.Combine(dir, candidate + ".zip"));
                if (!exists) return n;
                n++;
            }
        }

        private class BackupManifest
        {
            [JsonProperty("kind")] public string Kind { get; set; }
            [JsonProperty("version")] public string Version { get; set; }
            [JsonProperty("created")] public DateTime Created { get; set; }
            [JsonProperty("names")] public List<string> Names { get; set; }
            [JsonProperty("includeVersionSettings")] public bool IncludeVersionSettings { get; set; }
            [JsonProperty("base")] public string Base { get; set; }
            [JsonProperty("files")] public Dictionary<string, string> Files { get; set; }
        }
    }
}