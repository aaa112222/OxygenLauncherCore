using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Oxygen
{
    /// <summary>
    /// Java 运行时解析：自动扫描本机所有 Java 安装，识别主版本号，
    /// 并按 Minecraft 版本或加载器安装器的要求挑选最合适的运行时。
    /// </summary>
    public static class JavaResolver
    {
        private static readonly object _lock = new object();
        private static List<JavaRuntime> _cache;

        /// <summary>已探测到的 Java 运行时。</summary>
        public class JavaRuntime
        {
            public string Executable { get; set; }
            public int MajorVersion { get; set; }
            public string DisplayVersion { get; set; }
        }

        /// <summary>Java 选择结果：选中的运行时、目标主版本与提示信息。</summary>
        public class JavaSelection
        {
            public JavaRuntime Runtime { get; set; }
            public int RequiredMajor { get; set; }

            /// <summary>来源：config（用户指定）/ runtime（官方运行时目录）/ scan（本机扫描）。</summary>
            public string Source { get; set; }

            /// <summary>版本与运行时不完全匹配时的提示（可为 null）。</summary>
            public string Warning { get; set; }

            public string Executable => Runtime?.Executable;

            public bool IsExact => Runtime != null && RequiredMajor > 0 && Runtime.MajorVersion == RequiredMajor;
        }

        /// <summary>
        /// 解析 Java 可执行文件。
        /// </summary>
        /// <param name="options">启动器配置。</param>
        /// <param name="javaVersion">目标版本要求（来自版本 JSON 的 javaVersion），可为 null。</param>
        public static string Find(LauncherOptions options, JavaVersionInfo javaVersion = null)
        {
            return Select(options, javaVersion).Executable;
        }

        /// <summary>
        /// 选择 Java 运行时，返回完整结果（含所需主版本与不匹配提示）。
        /// 优先顺序：用户配置路径 → 官方运行时目录（runtime/）→ 本机扫描（精确匹配 → 最接近的更高版本 → 最高版本）。
        /// 不按常规安装的 Java（11/16/18/23 等）同样可被识别与选中。
        /// </summary>
        /// <param name="options">启动器配置。</param>
        /// <param name="javaVersion">版本 JSON 的 javaVersion，可为 null。</param>
        /// <param name="versionId">版本 id，用于读取按版本指定的 Java 与推断所需主版本。</param>
        public static JavaSelection Select(LauncherOptions options, JavaVersionInfo javaVersion = null, string versionId = null)
        {
            return SelectCore(options, ResolveRequiredMajor(options, javaVersion, versionId), versionId, javaVersion);
        }

        /// <summary>按 Minecraft 版本号选择 Java（加载器安装器等场景，忽略配置中的强制主版本）。</summary>
        public static JavaSelection SelectForMc(LauncherOptions options, string mcVersion)
        {
            return SelectCore(options, RequiredMajorForMc(mcVersion), mcVersion, null);
        }

        private static JavaSelection SelectCore(LauncherOptions options, int required, string versionId, JavaVersionInfo javaVersion)
        {

            // 1) 用户指定（LauncherOptions.JavaExecutable 或配置文件的 javaPath / javaByVersion）
            var explicitPath = ExplicitPath(options, versionId);
            if (!string.IsNullOrEmpty(explicitPath))
            {
                var probed = File.Exists(explicitPath) ? Probe(explicitPath) : null;
                var runtime = probed ?? new JavaRuntime
                {
                    Executable = explicitPath,
                    MajorVersion = 0,
                    DisplayVersion = File.Exists(explicitPath) ? "未知" : "文件不存在"
                };
                return new JavaSelection
                {
                    Runtime = runtime,
                    RequiredMajor = required,
                    Source = "config",
                    Warning = !File.Exists(explicitPath)
                        ? "配置中指定的 Java 不存在：" + explicitPath
                        : BuildWarning(required, runtime, true)
                };
            }

            // 2) 官方启动器下载的运行时（runtime/ 目录），与版本 JSON 的 component 对应
            if (javaVersion != null && !string.IsNullOrEmpty(javaVersion.Component))
            {
                var component = javaVersion.Component;
                var platform = Util.IsWindows() ? "windows" : Util.IsMac() ? "mac-os" : "linux";
                var javaBin = Path.Combine(options.RuntimesDir, component, platform, component, "bin",
                    Util.IsWindows() ? "java.exe" : "java");
                if (File.Exists(javaBin))
                {
                    var probed = Probe(javaBin);
                    return new JavaSelection
                    {
                        Runtime = probed ?? new JavaRuntime { Executable = javaBin, MajorVersion = required, DisplayVersion = component },
                        RequiredMajor = required,
                        Source = "runtime"
                    };
                }
            }

            // 3) 本机扫描
            var runtimes = Discover(options);
            if (runtimes.Count == 0)
                throw new InvalidOperationException(
                    "未找到任何 Java 运行时。请安装 Java，或在 " + OxygenConfig.PathFor(options.MinecraftDirectory) +
                    " 中设置 javaPath，或设置 LauncherOptions.JavaExecutable / JAVA_HOME。");

            var chosen = PickRuntime(runtimes, required);
            return new JavaSelection
            {
                Runtime = chosen,
                RequiredMajor = required,
                Source = "scan",
                Warning = BuildWarning(required, chosen)
            };
        }

        private static JavaRuntime PickRuntime(List<JavaRuntime> runtimes, int requiredMajor)
        {
            var ascending = runtimes.OrderBy(r => r.MajorVersion).ToList();
            if (requiredMajor <= 0) return ascending.Last();

            var exact = ascending.FirstOrDefault(r => r.MajorVersion == requiredMajor);
            if (exact != null) return exact;

            var higher = ascending.FirstOrDefault(r => r.MajorVersion > requiredMajor);
            if (higher != null) return higher;

            return ascending.Last();
        }

        private static string BuildWarning(int required, JavaRuntime chosen, bool userSpecified = false)
        {
            if (chosen == null || required <= 0) return null;
            var actual = chosen.MajorVersion;
            if (actual <= 0) return "无法识别 Java 版本：" + chosen.Executable;
            if (actual == required) return null;

            if (userSpecified)
                return "配置指定的 Java " + actual + " 与版本所需 Java " + required +
                       " 不一致；若启动失败，请修改 Oxygen/config.json 中的 javaPath / javaByVersion。";

            if (required <= 8 && actual >= 9)
                return "该版本需要 Java 8，本机未找到 Java 8（已选用 Java " + actual +
                       "）。旧版游戏（1.16.5 及更早）在 Java 9+ 上很可能无法启动，建议安装 Java 8 或在 Oxygen/config.json 中指定 javaPath。";

            if (actual > required)
                return "版本推荐 Java " + required + "，本机选用最接近的 Java " + actual + "（通常可正常运行）。";

            return "版本需要 Java " + required + " 及以上，但本机最高只有 Java " + actual + "，请升级 Java。";
        }

        private static int ResolveRequiredMajor(LauncherOptions options, JavaVersionInfo javaVersion, string versionId)
        {
            // 用户在配置文件中强制指定 Java 主版本时以其为准
            var forced = options?.Config?.JavaMajor;
            if (forced.HasValue && forced.Value > 0) return forced.Value;

            if (javaVersion != null && javaVersion.MajorVersion > 0) return javaVersion.MajorVersion;
            if (!string.IsNullOrEmpty(versionId)) return RequiredMajorForMc(versionId);
            return 0;
        }

        private static string ExplicitPath(LauncherOptions options, string versionId)
        {
            if (options == null) return null;
            var fromConfig = options.Config?.GetJavaForVersion(versionId);
            if (!string.IsNullOrEmpty(fromConfig)) return fromConfig;
            return options.JavaExecutable;
        }

        /// <summary>按 Minecraft 版本号（如 1.20.1 / 1.21.4）推断所需的 Java 主版本。</summary>
        public static int RequiredMajorForMc(string mcVersion)
        {
            var v = ParseMcVersion(mcVersion);
            if (v == null || v.Length < 2) return 8;
            if (v[1] >= 21) return 21;
            if (v[1] >= 20 && v.Length >= 3 && v[2] >= 5) return 21;
            if (v[1] >= 17) return 17;
            return 8;
        }

        /// <summary>按 Minecraft 版本选择 Java（用于加载器安装器等场景）。</summary>
        public static string FindForMc(LauncherOptions options, string mcVersion)
        {
            return SelectForMc(options, mcVersion).Executable;
        }

        private static int[] ParseMcVersion(string mcVersion)
        {
            if (string.IsNullOrEmpty(mcVersion)) return null;
            var m = Regex.Match(mcVersion, @"^(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return null;
            var parts = new List<int> { int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value) };
            if (m.Groups[3].Success) parts.Add(int.Parse(m.Groups[3].Value));
            return parts.ToArray();
        }

        /// <summary>在全部已探测运行时中挑选：优先满足要求的最小版本，否则退化为最高版本。</summary>
        private static string SelectFromAll(LauncherOptions options, int requiredMajor)
        {
            var runtimes = Discover(options);
            if (runtimes.Count == 0)
                throw new InvalidOperationException(
                    "未找到任何 Java 运行时。请安装 Java 或设置 LauncherOptions.JavaExecutable / JAVA_HOME。");

            return PickRuntime(runtimes, requiredMajor).Executable;
        }

        /// <summary>返回本机全部可用 Java 运行时（带缓存）。</summary>
        public static List<JavaRuntime> Discover(LauncherOptions options)
        {
            lock (_lock)
            {
                if (_cache != null) return _cache;
                var list = new List<JavaRuntime>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                Action<string> tryAdd = exe =>
                {
                    if (string.IsNullOrEmpty(exe)) return;
                    try
                    {
                        if (!File.Exists(exe)) return;
                        var full = Path.GetFullPath(exe);
                        if (!seen.Add(full)) return;
                        var ver = Probe(full);
                        if (ver == null || ver.MajorVersion <= 0) return;
                        list.Add(ver);
                    }
                    catch { /* 忽略探测失败 */ }
                };

                // 1) JAVA_HOME
                var home = Environment.GetEnvironmentVariable("JAVA_HOME");
                if (!string.IsNullOrEmpty(home))
                    tryAdd(Path.Combine(home, "bin", "java.exe"));

                // 2) PATH
                foreach (var dir in CandidatePathDirs())
                    tryAdd(Path.Combine(dir, "java.exe"));

                // 3) 常见安装目录
                foreach (var root in InstallRoots())
                {
                    try
                    {
                        if (!Directory.Exists(root)) continue;
                        tryAdd(Path.Combine(root, "bin", "java.exe"));
                        foreach (var sub in Directory.GetDirectories(root))
                        {
                            tryAdd(Path.Combine(sub, "bin", "java.exe"));
                            foreach (var sub2 in Directory.GetDirectories(sub))
                                tryAdd(Path.Combine(sub2, "bin", "java.exe"));
                        }
                    }
                    catch { /* 忽略 */ }
                }

                // 4) 官方启动器下载的运行时
                if (options != null)
                {
                    try
                    {
                        if (Directory.Exists(options.RuntimesDir))
                        {
                            foreach (var comp in Directory.GetDirectories(options.RuntimesDir))
                            foreach (var plat in Directory.GetDirectories(comp))
                            foreach (var inner in Directory.GetDirectories(plat))
                                tryAdd(Path.Combine(inner, "bin", "java.exe"));
                        }
                    }
                    catch { /* 忽略 */ }
                }

                _cache = list.OrderByDescending(r => r.MajorVersion).ToList();
                return _cache;
            }
        }

        /// <summary>清除探测缓存（客户端在安装新 Java 后可调用）。</summary>
        public static void ResetCache()
        {
            lock (_lock) _cache = null;
        }

        private static IEnumerable<string> CandidatePathDirs()
        {
            var path = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrEmpty(path)) yield break;
            foreach (var dir in path.Split(Path.PathSeparator))
                if (!string.IsNullOrEmpty(dir)) yield return dir;
        }

        private static IEnumerable<string> InstallRoots()
        {
            if (Util.IsWindows())
            {
                var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (var p in new[] { pf, pf86 })
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    yield return Path.Combine(p, "Java");
                    yield return Path.Combine(p, "Eclipse Adoptium");
                    yield return Path.Combine(p, "Eclipse Foundation");
                    yield return Path.Combine(p, "Microsoft");
                    yield return Path.Combine(p, "Zulu");
                    yield return Path.Combine(p, "BellSoft");
                    yield return Path.Combine(p, "Amazon Corretto");
                    yield return Path.Combine(p, "Semeru");
                    yield return Path.Combine(p, "AdoptOpenJDK");
                    yield return Path.Combine(p, "RedHat");
                    yield return Path.Combine(p, "Temurin");
                }
                if (!string.IsNullOrEmpty(localApp))
                {
                    yield return Path.Combine(localApp, "Programs");
                    yield return Path.Combine(localApp, "Programs", "Eclipse Adoptium");
                }
            }
            else if (Util.IsMac())
            {
                yield return "/Library/Java/JavaVirtualMachines";
            }
            else
            {
                yield return "/usr/lib/jvm";
                yield return "/opt/java";
            }
        }

        /// <summary>执行 java -version 并解析主版本号。</summary>
        private static JavaRuntime Probe(string exe)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "-version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return null;
                    var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    p.WaitForExit(10000);
                    var m = Regex.Match(output, @"version\s+""([^""]+)""");
                    if (!m.Success) return null;
                    var ver = m.Groups[1].Value;
                    int major = ParseMajor(ver);
                    if (major <= 0) return null;
                    return new JavaRuntime { Executable = exe, MajorVersion = major, DisplayVersion = ver };
                }
            }
            catch { return null; }
        }

        private static int ParseMajor(string ver)
        {
            // 1.8.0_xxx -> 8；17.0.12 -> 17；21.0.13.1 -> 21
            var parts = ver.Split('.');
            if (parts.Length == 0) return 0;
            if (parts[0] == "1" && parts.Length > 1)
            {
                int v;
                return int.TryParse(parts[1], out v) ? v : 0;
            }
            int major;
            if (int.TryParse(parts[0], out major)) return major;
            return 0;
        }

        /// <summary>探测指定 java 可执行文件的主版本号（失败返回 0，不抛异常）。</summary>
        public static int ProbeMajor(string exe)
        {
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return 0;
            try { return Probe(exe)?.MajorVersion ?? 0; } catch { return 0; }
        }

        /// <summary>把 javaw.exe 转换为 java.exe（安装器需要标准输出）。</summary>
        public static string ToConsoleJava(string exe)
        {
            if (Util.IsWindows() && exe != null && exe.EndsWith("javaw.exe", StringComparison.OrdinalIgnoreCase))
                return exe.Substring(0, exe.Length - "javaw.exe".Length) + "java.exe";
            return exe;
        }

        /// <summary>把 java.exe 转换为 javaw.exe（启动游戏时避免控制台窗口）。</summary>
        public static string ToWindowlessJava(string exe)
        {
            if (Util.IsWindows() && exe != null && exe.EndsWith("java.exe", StringComparison.OrdinalIgnoreCase)
                && File.Exists(exe.Substring(0, exe.Length - "java.exe".Length) + "javaw.exe"))
                return exe.Substring(0, exe.Length - "java.exe".Length) + "javaw.exe";
            return exe;
        }
    }
}