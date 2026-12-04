using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace Oxygen
{
    /// <summary>实例导出结果（可直接提示用户）。</summary>
    public class InstanceExportResult
    {
        public string InstanceId { get; set; }
        public string FilePath { get; set; }
        public long Size { get; set; }
        public int FileCount { get; set; }

        public string ToText()
        {
            return "已导出实例 " + InstanceId + " → " + FilePath +
                   "（" + (Size / 1048576.0).ToString("F1") + " MB，" + FileCount + " 个文件）";
        }
    }

    /// <summary>回收站中的实例条目。</summary>
    public class TrashEntry
    {
        /// <summary>回收站目录名（id-时间戳）。</summary>
        public string Name { get; set; }

        /// <summary>删除前的实例 id（目录名）。</summary>
        public string OriginalId { get; set; }

        /// <summary>删除前的实例显示名。</summary>
        public string OriginalName { get; set; }

        /// <summary>回收站内的完整路径。</summary>
        public string Path { get; set; }

        public DateTime DeletedAt { get; set; }

        public string ToText()
        {
            return (string.IsNullOrEmpty(OriginalName) ? Name : OriginalName + "（" + Name + "）") +
                   "  删除于 " + DeletedAt.ToString("yyyy-MM-dd HH:mm");
        }
    }

    /// <summary>
    /// 实例管理：列举、创建、删除、复制、导出与导入实例。
    /// 实例全部存放在 &lt;mc&gt;/Oxygen/instances/&lt;id&gt;/，互不干扰。
    /// </summary>
    public class InstanceManager
    {
        /// <summary>导出目录：&lt;mc&gt;/Oxygen/exports。</summary>
        public const string ExportFolderName = "exports";

        /// <summary>回收站目录：&lt;mc&gt;/Oxygen/trash（删除实例默认移入这里）。</summary>
        public const string TrashFolderName = "trash";

        private readonly LauncherOptions _options;

        public InstanceManager(LauncherOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public string RootDir => _options.InstancesDir;

        /// <summary>实例导出目录（&lt;mc&gt;/Oxygen/exports）。</summary>
        public string ExportsDir => Path.Combine(_options.ConfigDir, ExportFolderName);

        /// <summary>列举所有实例（按最近游玩时间倒序）。</summary>
        public List<Instance> List()
        {
            var list = new List<Instance>();
            if (!Directory.Exists(RootDir)) return list;
            foreach (var dir in Directory.GetDirectories(RootDir))
            {
                try
                {
                    var inst = Instance.FromDirectory(dir);
                    if (inst != null) list.Add(inst);
                }
                catch { /* 跳过损坏的实例目录 */ }
            }
            return list
                .OrderByDescending(i => i.Config.LastPlayed ?? i.Config.CreatedAt)
                .ToList();
        }

        public Instance Get(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            var dir = Path.Combine(RootDir, id);
            if (!Directory.Exists(dir)) return null;
            return Instance.FromDirectory(dir);
        }

        /// <summary>创建实例；返回新建实例。</summary>
        public Instance Create(string name, string versionId, string loader = "vanilla", string loaderVersion = null)
        {
            if (string.IsNullOrWhiteSpace(versionId))
                throw new ArgumentException("必须指定游戏版本", nameof(versionId));

            var displayName = string.IsNullOrWhiteSpace(name) ? versionId : name.Trim();
            var id = UniqueId(Slug(displayName));
            var dir = Path.Combine(RootDir, id);

            var cfg = new InstanceConfig
            {
                Name = displayName,
                VersionId = versionId.Trim(),
                Loader = string.IsNullOrWhiteSpace(loader) ? "vanilla" : loader.Trim().ToLowerInvariant(),
                LoaderVersion = loaderVersion,
                Environment = new Dictionary<string, string>()
            };
            return Instance.CreateNew(id, dir, cfg);
        }

        /// <summary>删除实例（连同其目录与所有 Mod/存档）。</summary>
        public bool Delete(string id)
        {
            return Delete(id, false);
        }

        /// <summary>
        /// 删除实例。默认移入回收站（&lt;mc&gt;/Oxygen/trash），可随时还原；
        /// permanent=true 时直接彻底删除。
        /// </summary>
        public bool Delete(string id, bool permanent)
        {
            var inst = Get(id);
            if (inst == null) return false;
            try
            {
                if (!Directory.Exists(inst.Directory)) return false;
                if (permanent)
                {
                    Directory.Delete(inst.Directory, true);
                    return true;
                }
                return MoveToTrash(inst.Directory, inst.Id) != null;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>回收站目录：&lt;mc&gt;/Oxygen/trash。</summary>
        public string TrashDir => Path.Combine(_options.ConfigDir, TrashFolderName);

        /// <summary>回收站条目标记文件（记录原 id / 名称 / 删除时间）。</summary>
        private const string TrashMarkerFileName = "trash.json";

        private class TrashMarker
        {
            [JsonProperty("id")] public string Id { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("deletedAtUtc")] public DateTime DeletedAtUtc { get; set; }
        }

        /// <summary>把实例目录移入回收站，返回回收站内路径；失败返回 null。</summary>
        private string MoveToTrash(string instanceDir, string id)
        {
            Util.EnsureDirectory(TrashDir);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var target = Path.Combine(TrashDir, (id ?? "instance") + "-" + stamp);
            var n = 2;
            while (Directory.Exists(target)) target = Path.Combine(TrashDir, (id ?? "instance") + "-" + stamp + "-" + n++);
            Directory.Move(instanceDir, target);
            try
            {
                var cfg = InstanceConfig.Load(Path.Combine(target, Instance.ConfigFileName));
                var marker = new TrashMarker
                {
                    Id = id,
                    Name = cfg != null && !string.IsNullOrWhiteSpace(cfg.Name) ? cfg.Name : id,
                    DeletedAtUtc = DateTime.UtcNow
                };
                File.WriteAllText(Path.Combine(target, TrashMarkerFileName),
                    JsonConvert.SerializeObject(marker, Formatting.Indented), Encoding.UTF8);
            }
            catch { /* 标记写入失败不影响回收站本身 */ }
            return target;
        }

        /// <summary>列出回收站中的实例（按删除时间倒序）。</summary>
        public List<TrashEntry> ListTrash()
        {
            var list = new List<TrashEntry>();
            if (!Directory.Exists(TrashDir)) return list;
            foreach (var dir in Directory.GetDirectories(TrashDir))
            {
                try
                {
                    var name = Path.GetFileName(dir);
                    var marker = ReadMarker(dir);
                    var cfg = InstanceConfig.Load(Path.Combine(dir, Instance.ConfigFileName));
                    list.Add(new TrashEntry
                    {
                        Name = name,
                        Path = dir,
                        OriginalId = marker != null && !string.IsNullOrEmpty(marker.Id)
                            ? marker.Id
                            : Regex.Replace(name, @"-\d{8}-\d{6}(-\d+)?$", ""),
                        OriginalName = marker != null && !string.IsNullOrEmpty(marker.Name)
                            ? marker.Name
                            : (cfg != null ? cfg.Name : null),
                        DeletedAt = marker != null && marker.DeletedAtUtc != default(DateTime)
                            ? marker.DeletedAtUtc.ToLocalTime()
                            : Directory.GetCreationTime(dir)
                    });
                }
                catch { /* 跳过损坏的回收站条目 */ }
            }
            return list.OrderByDescending(e => e.DeletedAt).ToList();
        }

        private TrashMarker ReadMarker(string trashItemDir)
        {
            try
            {
                var path = Path.Combine(trashItemDir, TrashMarkerFileName);
                return File.Exists(path)
                    ? JsonConvert.DeserializeObject<TrashMarker>(File.ReadAllText(path, Encoding.UTF8))
                    : null;
            }
            catch { return null; }
        }

        /// <summary>从回收站还原实例（回收站条目名 / 原 id / 原名）；同名实例已存在时自动追加序号。</summary>
        public Instance RestoreFromTrash(string nameOrOriginalName, string newName = null)
        {
            var entry = ListTrash().FirstOrDefault(e =>
                string.Equals(e.Name, nameOrOriginalName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.OriginalId, nameOrOriginalName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.OriginalName, nameOrOriginalName, StringComparison.OrdinalIgnoreCase));
            if (entry == null) throw new ArgumentException("回收站中没有该实例: " + nameOrOriginalName, nameof(nameOrOriginalName));

            var cfg = InstanceConfig.Load(Path.Combine(entry.Path, Instance.ConfigFileName));
            var displayName = string.IsNullOrWhiteSpace(newName)
                ? (cfg != null && !string.IsNullOrWhiteSpace(cfg.Name) ? cfg.Name
                    : (!string.IsNullOrWhiteSpace(entry.OriginalId) ? entry.OriginalId : entry.Name))
                : newName.Trim();
            var newIdBase = string.IsNullOrWhiteSpace(newName)
                ? (!string.IsNullOrWhiteSpace(entry.OriginalId) ? entry.OriginalId : displayName)
                : displayName;
            var newId = UniqueId(Slug(newIdBase));
            var newDir = Path.Combine(RootDir, newId);

            Util.EnsureDirectory(RootDir);
            try { File.Delete(Path.Combine(entry.Path, TrashMarkerFileName)); } catch { }
            Directory.Move(entry.Path, newDir);

            var inst = Instance.FromDirectory(newDir);
            if (inst == null) throw new IOException("还原后无法读取实例: " + newDir);
            inst.Config.Name = displayName;
            inst.Save();
            return inst;
        }

        /// <summary>清空回收站（彻底删除其中所有实例）。</summary>
        public int EmptyTrash()
        {
            if (!Directory.Exists(TrashDir)) return 0;
            var count = 0;
            foreach (var dir in Directory.GetDirectories(TrashDir))
            {
                try { Directory.Delete(dir, true); count++; } catch { }
            }
            return count;
        }

        /// <summary>彻底删除回收站中超过指定天数的实例，返回删除数量。</summary>
        public int PurgeTrash(int olderThanDays)
        {
            if (!Directory.Exists(TrashDir) || olderThanDays <= 0) return 0;
            var cutoff = DateTime.Now.AddDays(-olderThanDays);
            var count = 0;
            foreach (var dir in Directory.GetDirectories(TrashDir))
            {
                try
                {
                    if (Directory.GetCreationTime(dir) >= cutoff) continue;
                    Directory.Delete(dir, true);
                    count++;
                }
                catch { }
            }
            return count;
        }

        /// <summary>复制实例（含 Mod、配置、存档），返回新实例。</summary>
        public Instance Duplicate(string id, string newName = null)
        {
            var src = Get(id);
            if (src == null) throw new ArgumentException("实例不存在: " + id, nameof(id));

            var displayName = string.IsNullOrWhiteSpace(newName) ? src.Name + " 副本" : newName.Trim();
            var newId = UniqueId(Slug(displayName));
            var newDir = Path.Combine(RootDir, newId);
            CopyDirectory(src.Directory, newDir);

            var inst = Instance.FromDirectory(newDir);
            if (inst == null)
            {
                var cfg = src.Config;
                cfg.Name = displayName;
                cfg.CreatedAt = DateTime.UtcNow;
                cfg.LastPlayed = null;
                return Instance.CreateNew(newId, newDir, cfg);
            }

            inst.Config.Name = displayName;
            inst.Config.CreatedAt = DateTime.UtcNow;
            inst.Config.LastPlayed = null;
            inst.Save();
            return inst;
        }

        private static void CopyDirectory(string source, string target)
        {
            Util.EnsureDirectory(target);
            foreach (var file in Directory.GetFiles(source))
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
            foreach (var dir in Directory.GetDirectories(source))
                CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }

        /// <summary>
        /// 导出实例为 zip（包含 instance.json、mods、config、saves、resourcepacks 等）。
        /// 运行时日志（logs）不打包，避免压缩包被撑大。
        /// destPath 为空时导出到 &lt;mc&gt;/Oxygen/exports/&lt;id&gt;-&lt;时间&gt;.zip，绝不覆盖已有文件。
        /// </summary>
        public InstanceExportResult Export(string id, string destPath = null, IProgress<string> progress = null)
        {
            var inst = Get(id);
            if (inst == null) throw new ArgumentException("实例不存在: " + id, nameof(id));

            if (string.IsNullOrWhiteSpace(destPath))
            {
                Util.EnsureDirectory(ExportsDir);
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                destPath = Path.Combine(ExportsDir, id + "-" + stamp + ".zip");
            }
            destPath = Path.GetFullPath(destPath);
            if (File.Exists(destPath)) throw new IOException("导出文件已存在，不会覆盖: " + destPath);

            var parent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(parent)) Util.EnsureDirectory(parent);

            var temp = destPath + ".tmp";
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }

            int count = 0;
            progress?.Report("正在打包实例 " + inst.Name + " ...");

            using (var zip = new ZipArchive(new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None),
                ZipArchiveMode.Create))
            {
                count = AddDirectoryToZip(zip, inst.Directory, null, progress);
            }

            if (File.Exists(destPath)) File.Delete(destPath);
            File.Move(temp, destPath);

            var result = new InstanceExportResult
            {
                InstanceId = inst.Id,
                FilePath = destPath,
                Size = new FileInfo(destPath).Length,
                FileCount = count
            };
            progress?.Report(result.ToText());
            return result;
        }

        private static int AddDirectoryToZip(ZipArchive zip, string dir, string prefix, IProgress<string> progress)
        {
            var count = 0;
            foreach (var file in Directory.GetFiles(dir))
            {
                var name = Path.GetFileName(file);
                if (string.Equals(name, "instance.lock", StringComparison.OrdinalIgnoreCase)) continue;
                var entryName = string.IsNullOrEmpty(prefix) ? name : prefix + "/" + name;
                var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var output = entry.Open())
                    input.CopyTo(output);
                count++;
                if (count % 200 == 0) progress?.Report("已打包 " + count + " 个文件 ...");
            }
            foreach (var sub in Directory.GetDirectories(dir))
            {
                var folder = Path.GetFileName(sub);
                if (string.Equals(folder, "logs", StringComparison.OrdinalIgnoreCase)) continue;
                var subPrefix = string.IsNullOrEmpty(prefix) ? folder : prefix + "/" + folder;
                count += AddDirectoryToZip(zip, sub, subPrefix, progress);
            }
            return count;
        }

        /// <summary>
        /// 从 zip 导入实例。解压到临时目录后校验 instance.json，再整体移入实例目录，
        /// 因此损坏的包不会留下半成品。newName 可覆盖实例显示名。
        /// </summary>
        public Instance Import(string zipPath, string newName = null, IProgress<string> progress = null)
        {
            zipPath = Path.GetFullPath(zipPath);
            if (!File.Exists(zipPath)) throw new FileNotFoundException("导入文件不存在: " + zipPath, zipPath);

            Util.EnsureDirectory(RootDir);
            var tempDir = Path.Combine(RootDir, ".import-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                progress?.Report("正在解压 " + Path.GetFileName(zipPath) + " ...");
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    foreach (var entry in zip.Entries)
                    {
                        var target = Path.GetFullPath(Path.Combine(tempDir, entry.FullName));
                        if (!target.StartsWith(Path.GetFullPath(tempDir) + Path.DirectorySeparatorChar) &&
                            !string.Equals(target, Path.GetFullPath(tempDir), StringComparison.OrdinalIgnoreCase))
                            throw new IOException("压缩包包含非法路径: " + entry.FullName);

                        if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                        {
                            Util.EnsureDirectory(target);
                            continue;
                        }
                        var dir = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(dir)) Util.EnsureDirectory(dir);
                        entry.ExtractToFile(target, true);
                    }
                }

                var config = InstanceConfig.Load(Path.Combine(tempDir, "instance.json"));
                if (config == null)
                {
                    // 兼容“包内多一层目录”的导出结构
                    var nested = Directory.GetDirectories(tempDir);
                    foreach (var d in nested)
                    {
                        var candidate = InstanceConfig.Load(Path.Combine(d, "instance.json"));
                        if (candidate == null) continue;
                        foreach (var sub in Directory.GetFileSystemEntries(d))
                        {
                            var target = Path.Combine(tempDir, Path.GetFileName(sub));
                            if (Directory.Exists(sub)) CopyDirectory(sub, target);
                            else File.Copy(sub, target, true);
                        }
                        Directory.Delete(d, true);
                        config = candidate;
                        break;
                    }
                }
                if (config == null) throw new IOException("不是有效的实例包（缺少 instance.json）: " + zipPath);

                var displayName = string.IsNullOrWhiteSpace(newName) ? config.Name : newName.Trim();
                if (string.IsNullOrWhiteSpace(displayName)) displayName = "导入实例";
                var newId = UniqueId(Slug(displayName));
                var newDir = Path.Combine(RootDir, newId);

                Directory.Move(tempDir, newDir);

                var inst = Instance.FromDirectory(newDir);
                if (inst == null) throw new IOException("导入后无法读取实例: " + newDir);

                inst.Config.Name = displayName;
                inst.Config.CreatedAt = DateTime.UtcNow;
                inst.Config.LastPlayed = null;
                inst.Save();
                progress?.Report("已导入实例 " + displayName + "（" + newId + "）");
                return inst;
            }
            catch
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
                throw;
            }
        }

        private string UniqueId(string baseId)
        {
            var id = baseId;
            var n = 2;
            while (Directory.Exists(Path.Combine(RootDir, id)))
                id = baseId + "-" + n++;
            return id;
        }

        private static string Slug(string name)
        {
            var s = (name ?? "").Trim().ToLowerInvariant();
            s = Regex.Replace(s, "[^a-z0-9\\u4e00-\\u9fa5\\-_]+", "-");
            s = s.Trim('-');
            if (string.IsNullOrEmpty(s)) s = "instance";
            if (s.Length > 40) s = s.Substring(0, 40).Trim('-');
            return s;
        }
    }
}