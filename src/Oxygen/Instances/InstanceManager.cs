using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Oxygen
{
    /// <summary>
    /// 实例管理：列举、创建、删除、复制实例。
    /// 实例全部存放在 &lt;mc&gt;/Oxygen/instances/&lt;id&gt;/，互不干扰。
    /// </summary>
    public class InstanceManager
    {
        private readonly LauncherOptions _options;

        public InstanceManager(LauncherOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public string RootDir => _options.InstancesDir;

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
            var inst = Get(id);
            if (inst == null) return false;
            try
            {
                if (Directory.Exists(inst.Directory)) Directory.Delete(inst.Directory, true);
                return true;
            }
            catch
            {
                return false;
            }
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