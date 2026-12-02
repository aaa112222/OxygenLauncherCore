using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Oxygen
{
    /// <summary>内存建议结果，可直接序列化给前端展示。</summary>
    public class MemoryRecommendation
    {
        public int MinMb { get; set; }
        public int MaxMb { get; set; }
        public long TotalPhysicalMb { get; set; }
        public long AvailablePhysicalMb { get; set; }
        public int JavaBitness { get; set; }
        public int ModCount { get; set; }
        public int RequiredJava { get; set; }
        public List<string> Notes { get; set; } = new List<string>();
        public string Explanation { get; set; }

        public string JvmArgs => "-Xms" + MinMb + "M -Xmx" + MaxMb + "M";

        public string ToText()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("建议内存: " + JvmArgs);
            if (!string.IsNullOrEmpty(Explanation)) sb.AppendLine("依据: " + Explanation);
            if (Notes.Count > 0)
                foreach (var n in Notes) sb.AppendLine("提示: " + n);
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// 自动内存分配：根据物理内存、Java 位数（32/64）、游戏版本与模组数量给出 -Xms/-Xmx。
    /// 不做固定值假设，低配机器不会被撑爆，高配机器也能得到足够堆内存。
    /// </summary>
    public static class MemoryAdvisor
    {
        private static readonly object _lock = new object();
        private static readonly Dictionary<string, int> _bitnessCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhys;
            public ulong AvailPhys;
            public ulong TotalPageFile;
            public ulong AvailPageFile;
            public ulong TotalVirtual;
            public ulong AvailVirtual;
            public ulong AvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

        public static long TotalPhysicalMb()
        {
            if (Util.IsWindows())
            {
                var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
                if (GlobalMemoryStatusEx(ref s)) return (long)(s.TotalPhys / 1024 / 1024);
                return 0;
            }
            return ReadLinuxMemInfo("MemTotal");
        }

        public static long AvailablePhysicalMb()
        {
            if (Util.IsWindows())
            {
                var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
                if (GlobalMemoryStatusEx(ref s)) return (long)(s.AvailPhys / 1024 / 1024);
                return 0;
            }
            return ReadLinuxMemInfo("MemAvailable");
        }

        private static long ReadLinuxMemInfo(string key)
        {
            try
            {
                var path = "/proc/meminfo";
                if (!File.Exists(path)) return 0;
                foreach (var line in File.ReadAllLines(path))
                {
                    if (!line.StartsWith(key + ":", StringComparison.Ordinal)) continue;
                    var m = Regex.Match(line, @"(\d+)");
                    if (m.Success) return long.Parse(m.Groups[1].Value) / 1024;
                }
            }
            catch { }
            return 0;
        }

        /// <summary>检测 Java 是 32 位还是 64 位（返回 32/64，未知返回 0）。</summary>
        public static int DetectBitness(string javaExecutable)
        {
            if (string.IsNullOrEmpty(javaExecutable)) return 0;
            lock (_lock)
            {
                int cached;
                if (_bitnessCache.TryGetValue(javaExecutable, out cached)) return cached;
            }

            var bit = 0;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = JavaResolver.ToConsoleJava(javaExecutable),
                    Arguments = "-XshowSettings:properties -version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        var text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                        p.WaitForExit(8000);
                        var m = Regex.Match(text, @"sun\.arch\.data\.model\s*=\s*(\d+)");
                        if (m.Success) bit = int.Parse(m.Groups[1].Value);
                        else if (Regex.IsMatch(text, @"64-Bit")) bit = 64;
                        else if (Regex.IsMatch(text, @"Client VM|32-Bit")) bit = 32;
                    }
                }
            }
            catch { }

            lock (_lock) _bitnessCache[javaExecutable] = bit;
            return bit;
        }

        /// <summary>统计某个版本已安装的模组数量（含 .jar 与 .jar.disabled）。</summary>
        public static int CountMods(LauncherOptions options, string versionId)
        {
            if (options == null) return 0;
            try
            {
                var dir = options.ModsDirFor(versionId);
                if (!Directory.Exists(dir)) return 0;
                var jars = Directory.GetFiles(dir, "*.jar", SearchOption.TopDirectoryOnly);
                var disabled = Directory.GetFiles(dir, "*.jar.disabled", SearchOption.TopDirectoryOnly);
                return jars.Length + disabled.Length;
            }
            catch { return 0; }
        }

        /// <summary>按机器与版本给出内存建议（配置文件中的 minMemoryMb/maxMemoryMb 优先）。</summary>
        public static MemoryRecommendation Recommend(LauncherOptions options, string versionId = null, string javaExecutable = null)
        {
            var total = TotalPhysicalMb();
            var avail = AvailablePhysicalMb();
            var mods = options != null ? CountMods(options, versionId) : 0;
            var bit = DetectBitness(javaExecutable);
            var mc = ParseMcVersion(versionId);

            var rec = new MemoryRecommendation
            {
                TotalPhysicalMb = total,
                AvailablePhysicalMb = avail,
                JavaBitness = bit,
                ModCount = mods,
                RequiredJava = JavaResolver.RequiredMajorForMc(versionId ?? "1.12.2")
            };

            int baseMax = mc >= 1.17 ? 4096 : mc >= 1.13 ? 3072 : 2048;
            int modBonus = mods <= 0 ? 0 : mods <= 30 ? 1024 : mods <= 100 ? 2048 : 3072;
            int desired = Math.Min(baseMax + modBonus, 8192);

            if (total > 0)
            {
                var reserve = Math.Max(2048L, (long)(total * 0.25));
                var cap = Math.Min((long)(total * 0.5), total - reserve);
                if (cap < 1024) cap = 1024;
                if (desired > cap)
                {
                    desired = (int)cap;
                    rec.Notes.Add("物理内存共 " + (total / 1024) + " GB，已自动下调上限以给系统留出余量。");
                }
                if (avail > 0 && avail < 1024)
                    rec.Notes.Add("当前可用内存偏低（" + avail + " MB），启动前建议关闭其他大型程序。");
            }

            if (bit == 32)
            {
                if (desired > 1024)
                {
                    desired = 1024;
                    rec.Notes.Add("检测到 32 位 Java，堆内存最多只能约 1 GB；安装 64 位 Java 才能分配更多内存。");
                }
            }
            else if (bit == 64 && total >= 8192)
            {
                rec.Notes.Add("已检测到 64 位 Java 与充足内存，可支撑大型整合包。");
            }

            desired = RoundDown(desired, 256);
            if (desired < 1024) desired = 1024;

            int min = RoundDown(Math.Max(512, desired / 4), 256);
            if (min > desired) min = desired;

            var cfg = options?.Config;
            if (cfg != null)
            {
                if (cfg.AutoMemory == false && !cfg.MaxMemoryMb.HasValue && desired > 4096)
                {
                    desired = 4096;
                    rec.Notes.Add("已关闭自动内存（autoMemory=false），使用保守上限 4096 MB。");
                }
                if (cfg.MaxMemoryMb.HasValue && cfg.MaxMemoryMb.Value > 0)
                {
                    desired = cfg.MaxMemoryMb.Value;
                    rec.Notes.Add("使用配置文件中的 maxMemoryMb = " + desired + " MB。");
                }
                if (cfg.MinMemoryMb.HasValue && cfg.MinMemoryMb.Value > 0)
                    min = cfg.MinMemoryMb.Value;
            }

            if (min > desired) min = desired;

            rec.MinMb = min;
            rec.MaxMb = desired;
            rec.Explanation = string.Format(
                "版本 {0}，物理内存 {1} GB（可用 {2} GB），模组 {3} 个，Java {4} 位",
                versionId ?? "未知",
                total > 0 ? (total / 1024.0).ToString("F1") : "未知",
                avail > 0 ? (avail / 1024.0).ToString("F1") : "未知",
                mods,
                bit > 0 ? bit.ToString() : "未知");

            return rec;
        }

        private static int RoundDown(int value, int unit)
        {
            if (unit <= 0) return value;
            return (value / unit) * unit;
        }

        private static int ParseMcVersion(string versionId)
        {
            if (string.IsNullOrEmpty(versionId)) return 0;
            var m = Regex.Match(versionId, @"(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return 0;
            var major = int.Parse(m.Groups[1].Value);
            var minor = int.Parse(m.Groups[2].Value);
            var patch = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
            return major * 10000 + minor * 100 + patch;
        }
    }
}