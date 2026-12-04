using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Oxygen.Mods
{
    /// <summary>mods 目录中的一个 Mod 文件（含启用状态）。</summary>
    public class ModFileInfo
    {
        /// <summary>磁盘上的文件名（禁用时为 xxx.jar.disabled）。</summary>
        public string FileName { get; set; }

        /// <summary>去掉 .disabled 后的原始文件名。</summary>
        public string BaseName { get; set; }

        public bool Enabled { get; set; }
        public long Size { get; set; }
        public string Path { get; set; }

        public string ToText()
        {
            return FileName + (Enabled ? "" : "  [已禁用]");
        }
    }

    /// <summary>
    /// Mod 启用 / 禁用：通过把 xxx.jar 改名为 xxx.jar.disabled 实现。
    /// 游戏与 ModPreflight 都只加载 .jar，因此改名即等于禁用，且文件仍留在原目录可随时恢复。
    /// </summary>
    public static class ModToggle
    {
        /// <summary>禁用后缀（与 ModPreflight / MemoryAdvisor 保持一致）。</summary>
        public const string DisabledSuffix = ".disabled";

        /// <summary>列出 mods 目录中的 .jar 与 .jar.disabled（按文件名排序）。</summary>
        public static List<ModFileInfo> List(string modsDir)
        {
            var list = new List<ModFileInfo>();
            if (string.IsNullOrEmpty(modsDir) || !Directory.Exists(modsDir)) return list;

            foreach (var path in Directory.GetFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly)
                         .Concat(Directory.GetFiles(modsDir, "*.jar" + DisabledSuffix, SearchOption.TopDirectoryOnly)))
            {
                var name = Path.GetFileName(path);
                if (name.Contains(".jar.bak")) continue;
                var enabled = !name.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase);
                var baseName = enabled ? name : name.Substring(0, name.Length - DisabledSuffix.Length);
                list.Add(new ModFileInfo
                {
                    FileName = name,
                    BaseName = baseName,
                    Enabled = enabled,
                    Size = new FileInfo(path).Length,
                    Path = path
                });
            }
            return list.OrderBy(m => m.BaseName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>判断文件名是否处于启用状态。</summary>
        public static bool IsEnabled(string fileName)
        {
            return !string.IsNullOrEmpty(fileName) &&
                   !fileName.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 设置 Mod 启用状态。fileName 可以是 mods 目录内的文件名（含或不含 .disabled）。
        /// 返回是否成功到达目标状态；文件不存在时返回 false。
        /// </summary>
        public static bool SetEnabled(string modsDir, string fileName, bool enabled)
        {
            if (string.IsNullOrWhiteSpace(modsDir) || string.IsNullOrWhiteSpace(fileName)) return false;
            var path = Path.Combine(modsDir, Path.GetFileName(fileName));
            if (!File.Exists(path))
            {
                // 传入的是启用态文件名，但实际被禁用
                var alt = path + DisabledSuffix;
                if (File.Exists(alt)) path = alt;
                else return false;
            }

            var current = Path.GetFileName(path);
            var isEnabled = IsEnabled(current);
            if (isEnabled == enabled) return true;

            var target = enabled
                ? path.Substring(0, path.Length - DisabledSuffix.Length)
                : path + DisabledSuffix;

            if (File.Exists(target)) File.Delete(target);
            File.Move(path, target);
            return true;
        }

        /// <summary>禁用全部 Mod，返回被禁用的数量。</summary>
        public static int DisableAll(string modsDir)
        {
            var count = 0;
            foreach (var mod in List(modsDir).Where(m => m.Enabled))
                if (SetEnabled(modsDir, mod.FileName, false)) count++;
            return count;
        }

        /// <summary>启用全部 Mod，返回被启用的数量。</summary>
        public static int EnableAll(string modsDir)
        {
            var count = 0;
            foreach (var mod in List(modsDir).Where(m => !m.Enabled))
                if (SetEnabled(modsDir, mod.FileName, true)) count++;
            return count;
        }
    }
}