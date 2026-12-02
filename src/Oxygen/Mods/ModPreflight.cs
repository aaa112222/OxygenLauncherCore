using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace Oxygen
{
    /// <summary>单个 Mod 的元数据（从 jar 内的 fabric.mod.json / mods.toml / mcmod.info 解析）。</summary>
    public class ModInfo
    {
        public string FileName { get; set; }
        public string ModId { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }

        /// <summary>元数据来源：fabric / quilt / forge / neoforge / legacy。</summary>
        public string Loader { get; set; }

        public List<ModDependency> Dependencies { get; set; } = new List<ModDependency>();
    }

    public class ModDependency
    {
        public string ModId { get; set; }
        public bool Required { get; set; }
        public string VersionRange { get; set; }
    }

    /// <summary>预校验发现的问题（Severity：error 阻断启动 / warn 仅提示）。</summary>
    public class ModIssue
    {
        public string Severity { get; set; }
        public string FileName { get; set; }
        public string ModId { get; set; }
        public string Message { get; set; }
    }

    /// <summary>Mod 预校验结果。</summary>
    public class ModPreflightResult
    {
        public string ModsDir { get; set; }
        public List<ModInfo> Mods { get; set; } = new List<ModInfo>();
        public List<ModIssue> Issues { get; set; } = new List<ModIssue>();

        public bool HasErrors => Issues.Any(i => i.Severity == "error");
        public bool Ok => !HasErrors;

        public string ToText()
        {
            if (Mods.Count == 0) return "Mod 预校验：未检测到 Mod";
            var sb = new StringBuilder();
            sb.Append("Mod 预校验：共 ").Append(Mods.Count).Append(" 个 Mod");
            sb.Append(Issues.Count == 0 ? "，未发现问题" : "，" + Issues.Count + " 个问题");
            foreach (var issue in Issues)
                sb.Append(Environment.NewLine)
                  .Append(issue.Severity == "error" ? "[错误] " : "[警告] ")
                  .Append(issue.Message);
            return sb.ToString();
        }
    }

    /// <summary>
    /// 启动前 Mod 预校验：扫描 mods 目录，解析每个 jar 的元数据，
    /// 检查缺失前置依赖与 Mod ID 冲突（重复安装同一 Mod）。
    /// 完全离线，不联网，不修改任何文件。
    /// </summary>
    public static class ModPreflight
    {
        private static readonly HashSet<string> BuiltInMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "minecraft", "java", "forge", "neoforge", "fabricloader", "fabric-loader",
            "fabric_loader", "quilt_loader", "quiltloader", "quilted_loader", "bukkit", "spigot"
        };

        public static ModPreflightResult Run(LauncherOptions options, string gameDir, string loader = null)
        {
            var modsDir = Path.Combine(gameDir ?? "", "mods");
            var result = new ModPreflightResult { ModsDir = modsDir };
            if (!Directory.Exists(modsDir)) return result;

            foreach (var file in Directory.GetFiles(modsDir).Where(IsModFile).OrderBy(f => f))
            {
                try
                {
                    var info = Parse(file);
                    if (info == null) continue;
                    info.FileName = Path.GetFileName(file);
                    result.Mods.Add(info);
                }
                catch (Exception ex)
                {
                    result.Issues.Add(new ModIssue
                    {
                        Severity = "warn",
                        FileName = Path.GetFileName(file),
                        Message = "无法读取 " + Path.GetFileName(file) + " 的元数据：" + ex.Message
                    });
                }
            }

            CheckDuplicates(result);
            CheckDependencies(result);
            if (!string.IsNullOrEmpty(loader)) CheckLoader(result, loader);
            return result;
        }

        private static bool IsModFile(string path)
        {
            var name = Path.GetFileName(path).ToLowerInvariant();
            if (!name.EndsWith(".jar")) return false;
            return !name.StartsWith(".") && !name.EndsWith(".jar.disabled") && !name.Contains(".jar.bak");
        }

        private static void CheckDuplicates(ModPreflightResult result)
        {
            foreach (var group in result.Mods.Where(m => !string.IsNullOrEmpty(m.ModId))
                         .GroupBy(m => m.ModId, StringComparer.OrdinalIgnoreCase))
            {
                if (group.Count() <= 1) continue;
                var files = string.Join("、", group.Select(m => m.FileName));
                result.Issues.Add(new ModIssue
                {
                    Severity = "error",
                    ModId = group.Key,
                    Message = "Mod ID 冲突：\"" + group.Key + "\" 被多个文件重复提供（" + files + "），请只保留一个"
                });
            }
        }

        private static void CheckDependencies(ModPreflightResult result)
        {
            var present = new HashSet<string>(
                result.Mods.Where(m => !string.IsNullOrEmpty(m.ModId)).Select(m => m.ModId),
                StringComparer.OrdinalIgnoreCase);

            foreach (var mod in result.Mods)
            {
                foreach (var dep in mod.Dependencies)
                {
                    if (!dep.Required) continue;
                    if (string.IsNullOrEmpty(dep.ModId)) continue;
                    if (BuiltInMods.Contains(dep.ModId)) continue;
                    if (present.Contains(dep.ModId)) continue;

                    result.Issues.Add(new ModIssue
                    {
                        Severity = "error",
                        FileName = mod.FileName,
                        ModId = mod.ModId,
                        Message = mod.FileName + " 缺少必需前置 Mod：\"" + dep.ModId +
                                  "\"（版本要求 " + (string.IsNullOrEmpty(dep.VersionRange) ? "任意" : dep.VersionRange) + "）"
                    });
                }
            }
        }

        private static void CheckLoader(ModPreflightResult result, string loader)
        {
            var expected = loader.Trim().ToLowerInvariant();
            foreach (var mod in result.Mods)
            {
                if (string.IsNullOrEmpty(mod.Loader) || mod.Loader == "unknown") continue;
                var actual = mod.Loader.ToLowerInvariant();
                if (actual == expected) continue;
                if (expected == "neoforge" && actual == "forge") continue;
                result.Issues.Add(new ModIssue
                {
                    Severity = "warn",
                    FileName = mod.FileName,
                    ModId = mod.ModId,
                    Message = mod.FileName + " 是 " + actual + " 的 Mod，而当前实例加载器是 " + expected
                });
            }
        }

        private static ModInfo Parse(string path)
        {
            using (var zip = ZipFile.OpenRead(path))
            {
                var fabric = FindEntry(zip, "fabric.mod.json");
                if (fabric != null) return ParseFabricJson(zip, fabric, "fabric");

                var quilt = FindEntry(zip, "quilt.mod.json");
                if (quilt != null) return ParseFabricJson(zip, quilt, "quilt");

                var neoforge = FindEntry(zip, "META-INF/neoforge.mods.toml");
                if (neoforge != null) return ParseToml(zip, neoforge, "neoforge");

                var forge = FindEntry(zip, "META-INF/mods.toml");
                if (forge != null) return ParseToml(zip, forge, "forge");

                var legacy = FindEntry(zip, "mcmod.info");
                if (legacy != null) return ParseLegacy(zip, legacy);
            }
            return null;
        }

        private static ZipArchiveEntry FindEntry(ZipArchive zip, string name)
        {
            return zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, name, StringComparison.OrdinalIgnoreCase));
        }

        private static string ReadText(ZipArchiveEntry entry)
        {
            using (var stream = entry.Open())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        private static ModInfo ParseFabricJson(ZipArchive zip, ZipArchiveEntry entry, string loader)
        {
            JObject root;
            try { root = JObject.Parse(ReadText(entry)); }
            catch { return null; }

            var node = root;
            if (loader == "quilt")
            {
                node = (JObject)root["quilt_loader"];
                if (node == null) node = root;
            }

            var info = new ModInfo
            {
                Loader = loader,
                ModId = (string)node["id"],
                Name = (string)node["name"],
                Version = node["version"] is JValue ? (string)node["version"] : null
            };

            var depends = node["depends"] as JObject;
            if (depends != null)
            {
                foreach (var prop in depends.Properties())
                {
                    info.Dependencies.Add(new ModDependency
                    {
                        ModId = prop.Name,
                        Required = true,
                        VersionRange = prop.Value.Type == JTokenType.String ? (string)prop.Value : null
                    });
                }
            }

            var breaks = node["breaks"] as JObject;
            if (breaks != null)
            {
                foreach (var prop in breaks.Properties())
                {
                    info.Dependencies.Add(new ModDependency
                    {
                        ModId = prop.Name,
                        Required = false,
                        VersionRange = prop.Value.Type == JTokenType.String ? (string)prop.Value : null
                    });
                }
            }
            return info;
        }

        private static ModInfo ParseToml(ZipArchive zip, ZipArchiveEntry entry, string loader)
        {
            var text = ReadText(entry);
            var info = new ModInfo { Loader = loader };

            var section = "";
            string pendingId = null, pendingVersion = null;
            var dependencies = new List<ModDependency>();
            ModDependency currentDep = null;

            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;

                if (line.StartsWith("[["))
                {
                    section = line.TrimStart('[').TrimEnd(']').Trim();
                    if (section.StartsWith("dependencies", StringComparison.OrdinalIgnoreCase))
                        currentDep = new ModDependency { Required = true };
                    continue;
                }
                if (line.StartsWith("[")) { section = ""; currentDep = null; continue; }

                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq).Trim();
                var val = line.Substring(eq + 1).Trim().Trim('"', '\'');

                if (section == "mods")
                {
                    if (key == "modId" && pendingId == null) pendingId = val;
                    else if (key == "version" && pendingVersion == null) pendingVersion = val;
                    else if (key == "displayName" && info.Name == null) info.Name = val;
                }
                else if (section.StartsWith("dependencies", StringComparison.OrdinalIgnoreCase) && currentDep != null)
                {
                    if (key == "modId") currentDep.ModId = val;
                    else if (key == "mandatory") currentDep.Required = val.Equals("true", StringComparison.OrdinalIgnoreCase);
                    else if (key == "versionRange") currentDep.VersionRange = val;
                    if (!dependencies.Contains(currentDep)) dependencies.Add(currentDep);
                }
            }

            info.ModId = pendingId;
            info.Version = pendingVersion;
            info.Dependencies = dependencies;
            return info;
        }

        private static ModInfo ParseLegacy(ZipArchive zip, ZipArchiveEntry entry)
        {
            var text = ReadText(entry).Trim();
            JToken token;
            try
            {
                token = text.StartsWith("[") ? (JToken)JArray.Parse(text) : JObject.Parse(text);
            }
            catch { return null; }

            var obj = token is JArray ? ((JArray)token).FirstOrDefault() as JObject : token as JObject;
            if (obj == null) return null;

            var info = new ModInfo
            {
                Loader = "legacy",
                ModId = (string)obj["modid"],
                Name = (string)obj["name"],
                Version = (string)obj["version"]
            };

            var required = obj["requiredMods"] as JArray;
            if (required != null)
            {
                foreach (var item in required)
                {
                    var s = item.Type == JTokenType.String ? (string)item : null;
                    if (string.IsNullOrEmpty(s)) continue;
                    var id = s.Split(':')[0];
                    info.Dependencies.Add(new ModDependency { ModId = id, Required = true });
                }
            }
            return info;
        }
    }
}