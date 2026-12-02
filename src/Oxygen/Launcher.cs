using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Oxygen
{
    public class LaunchSettings
    {
        public string VersionId { get; set; }
        public string PlayerName { get; set; } = "Player";
        public string Uuid { get; set; } = "00000000000000000000000000000000";
        public string AccessToken { get; set; } = "0";

        /// <summary>最小堆内存；0 表示自动（取自动建议值的 1/4）。</summary>
        public int MinMemoryMb { get; set; }

        /// <summary>最大堆内存；0 表示自动按机器与模组数量计算（见 MemoryAdvisor）。</summary>
        public int MaxMemoryMb { get; set; }

        public int? Width { get; set; }
        public int? Height { get; set; }
        public string ExtraJvmArgs { get; set; }
        public string ExtraGameArgs { get; set; }
        public bool Demo { get; set; }
    }

    public class LaunchPlan
    {
        public string VersionId { get; set; }
        public string JavaExecutable { get; set; }
        public string WorkingDirectory { get; set; }
        public List<string> JvmArgs { get; set; } = new List<string>();
        public List<string> GameArgs { get; set; } = new List<string>();
        public string MainClass { get; set; }
        public string ClassPath { get; set; }
        public int MinMemoryMb { get; set; }
        public int MaxMemoryMb { get; set; }
        public MemoryRecommendation Memory { get; set; }

        public string ToCommandLine()
        {
            var parts = new List<string>();
            parts.Add(Quote(JavaExecutable));
            parts.AddRange(JvmArgs.Select(Quote));
            parts.Add(Quote(MainClass));
            parts.AddRange(GameArgs.Select(Quote));
            return string.Join(" ", parts);
        }

        private static string Quote(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            if (s.Contains(" ")) return "\"" + s + "\"";
            return s;
        }
    }

    /// <summary>组装启动参数并启动游戏进程。</summary>
    public class Launcher
    {
        public const string LauncherName = "Oxygen";
        public const string LauncherVersion = "1.0.0";

        private readonly LauncherOptions _options;

        public Launcher(LauncherOptions options)
        {
            _options = options;
        }

        public LaunchPlan BuildPlan(MinecraftVersion version, InstallResult install, LaunchSettings settings)
        {
            var javaExecutable = ResolveJava(version);
            var memory = ResolveMemory(version.Id, javaExecutable, settings);
            LastMemory = memory;
            var nativesDir = install.NativesDir;
            var gameDir = _options.GameDir(version.Id);

            var classPath = install.ClassPathJars;
            if (install.ClientJarPath != null) classPath.Add(install.ClientJarPath);
            var cp = string.Join(Path.PathSeparator.ToString(), classPath.Distinct());

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["auth_player_name"] = settings.PlayerName,
                ["version_name"] = version.Id,
                ["game_directory"] = gameDir,
                ["assets_root"] = _options.AssetsDir,
                ["assets_index_name"] = version.AssetIndex?.Id ?? version.Assets ?? version.Id,
                ["auth_uuid"] = settings.Uuid,
                ["auth_access_token"] = settings.AccessToken,
                ["auth_session"] = settings.AccessToken,
                ["clientid"] = "",
                ["auth_xuid"] = "",
                ["user_type"] = "msa",
                ["user_properties"] = "{}",
                ["version_type"] = version.Type ?? "release",
                ["natives_directory"] = nativesDir,
                ["launcher_name"] = LauncherName,
                ["launcher_version"] = LauncherVersion,
                ["classpath"] = cp,
                ["game_assets"] = _options.AssetsDir,
                ["resolution_width"] = settings.Width?.ToString() ?? "854",
                ["resolution_height"] = settings.Height?.ToString() ?? "480",
                ["library_directory"] = _options.LibrariesDir,
                ["classpath_separator"] = Path.PathSeparator.ToString(),
                ["quickPlayPath"] = "",
                ["quickPlaySingleplayer"] = "",
                ["quickPlayMultiplayer"] = "",
                ["quickPlayRealms"] = ""
            };

            // log4j 配置路径占位符（新旧版本均使用 ${path}）
            if (version.Logging?.Client?.File != null)
                map["path"] = Path.Combine(_options.AssetsDir, "log_configs", version.Logging.Client.File.Id);

            var jvmArgs = new List<string>();
            foreach (var tok in version.Arguments?.Jvm ?? new List<JToken>())
            {
                if (tok.Type == JTokenType.String) jvmArgs.Add(Substitute(tok.Value<string>(), map));
                else if (tok.Type == JTokenType.Object) AddConditional(tok, jvmArgs, map, settings.Demo);
            }

            // 旧版本 JSON 无 arguments.jvm，需手动注入 classpath 与 native 路径
            if (!jvmArgs.Any(a => a.StartsWith("-cp", StringComparison.OrdinalIgnoreCase) ||
                                  a.StartsWith("-classpath", StringComparison.OrdinalIgnoreCase)))
            {
                jvmArgs.Add("-cp");
                jvmArgs.Add(cp);
            }
            if (!jvmArgs.Any(a => a.StartsWith("-Djava.library.path=", StringComparison.OrdinalIgnoreCase)))
                jvmArgs.Add("-Djava.library.path=" + nativesDir);

            // 内存参数
            if (!jvmArgs.Any(a => a.StartsWith("-Xmx"))) jvmArgs.Insert(0, "-Xmx" + memory.MaxMb + "M");
            if (!jvmArgs.Any(a => a.StartsWith("-Xms"))) jvmArgs.Insert(0, "-Xms" + memory.MinMb + "M");
            if (!jvmArgs.Contains("-Dminecraft.launcher.brand=" + LauncherName))
                jvmArgs.Add("-Dminecraft.launcher.brand=" + LauncherName);
            if (!string.IsNullOrEmpty(settings.ExtraJvmArgs))
                jvmArgs.AddRange(SplitArgs(settings.ExtraJvmArgs));

            // logging 参数
            if (version.Logging?.Client != null && !string.IsNullOrEmpty(version.Logging.Client.Argument))
            {
                var logArg = Substitute(version.Logging.Client.Argument, map);
                jvmArgs.AddRange(SplitArgs(logArg));
            }

            var gameArgs = new List<string>();
            if (!string.IsNullOrEmpty(version.MinecraftArguments))
            {
                gameArgs.AddRange(SplitArgs(Substitute(version.MinecraftArguments, map)));
            }
            foreach (var tok in version.Arguments?.Game ?? new List<JToken>())
            {
                if (tok.Type == JTokenType.String) gameArgs.Add(Substitute(tok.Value<string>(), map));
                else if (tok.Type == JTokenType.Object) AddConditional(tok, gameArgs, map, settings.Demo);
            }
            if (!string.IsNullOrEmpty(settings.ExtraGameArgs))
                gameArgs.AddRange(SplitArgs(settings.ExtraGameArgs));

            return new LaunchPlan
            {
                VersionId = version.Id,
                JavaExecutable = javaExecutable,
                WorkingDirectory = gameDir,
                JvmArgs = jvmArgs,
                GameArgs = gameArgs,
                MainClass = version.MainClass ?? "net.minecraft.client.main.Main",
                ClassPath = cp,
                MinMemoryMb = memory.MinMb,
                MaxMemoryMb = memory.MaxMb,
                Memory = memory
            };
        }

        public Process Launch(LaunchPlan plan)
        {
            var psi = BuildStartInfo(plan);
            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (s, e) => { if (e.Data != null) Console.WriteLine(e.Data); };
            proc.ErrorDataReceived += (s, e) => { if (e.Data != null) Console.Error.WriteLine(e.Data); };
            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            return proc;
        }

        /// <summary>启动游戏并返回可监控/可诊断的会话（推荐客户端使用）。</summary>
        public GameSession LaunchSession(LaunchPlan plan)
        {
            var psi = BuildStartInfo(plan);
            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var logDir = Path.Combine(plan.WorkingDirectory, "Oxygen", "logs");
            Util.EnsureDirectory(logDir);
            var logPath = Path.Combine(logDir, "game-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");

            var session = new GameSession(proc, plan, plan.VersionId, logPath, _options, LastJavaSelection);
            try { session.Start(); }
            catch (Exception ex) { session.MarkStartFailed(ex); }
            return session;
        }

        private static ProcessStartInfo BuildStartInfo(LaunchPlan plan)
        {
            var psi = new ProcessStartInfo
            {
                FileName = plan.JavaExecutable,
                WorkingDirectory = plan.WorkingDirectory,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = false
            };
            var argsList = new List<string>();
            argsList.AddRange(plan.JvmArgs);
            argsList.Add(plan.MainClass);
            argsList.AddRange(plan.GameArgs);
            psi.Arguments = Util.BuildArgs(argsList);
            return psi;
        }

        private MemoryRecommendation ResolveMemory(string versionId, string javaExecutable, LaunchSettings settings)
        {
            if (settings.MaxMemoryMb > 0)
            {
                var min = settings.MinMemoryMb > 0 ? settings.MinMemoryMb : Math.Max(512, settings.MaxMemoryMb / 2);
                if (min > settings.MaxMemoryMb) min = settings.MaxMemoryMb;
                return new MemoryRecommendation
                {
                    MinMb = min,
                    MaxMb = settings.MaxMemoryMb,
                    Explanation = "由调用方显式指定",
                    TotalPhysicalMb = MemoryAdvisor.TotalPhysicalMb()
                };
            }

            var rec = MemoryAdvisor.Recommend(_options, versionId, javaExecutable);
            if (settings.MinMemoryMb > 0 && settings.MinMemoryMb <= rec.MaxMb) rec.MinMb = settings.MinMemoryMb;
            return rec;
        }

        private static void AddConditional(JToken tok, List<string> args, Dictionary<string, string> map, bool demo)
        {
            var rules = tok["rules"];
            var allow = RuleEvaluator.Allows(rules?.ToObject<List<Rule>>(), demo);
            if (!allow) return;
            var value = tok["value"];
            if (value == null) return;
            if (value.Type == JTokenType.String)
                args.Add(Substitute(value.Value<string>(), map));
            else if (value.Type == JTokenType.Array)
                foreach (var v in value)
                    if (v.Type == JTokenType.String)
                        args.Add(Substitute(v.Value<string>(), map));
        }

        private static string Substitute(string s, Dictionary<string, string> map)
        {
            if (string.IsNullOrEmpty(s)) return s;
            foreach (var kv in map)
            {
                var key = "${" + kv.Key + "}";
                if (s.IndexOf(key, StringComparison.Ordinal) >= 0)
                    s = s.Replace(key, kv.Value);
            }
            return s;
        }

        private static IEnumerable<string> SplitArgs(string s)
        {
            // 简单按空格切分（保留引号分组）
            var list = new List<string>();
            var cur = "";
            var inQuote = false;
            foreach (var c in s ?? "")
            {
                if (c == '"') { inQuote = !inQuote; continue; }
                if (c == ' ' && !inQuote) { if (cur.Length > 0) { list.Add(cur); cur = ""; } continue; }
                cur += c;
            }
            if (cur.Length > 0) list.Add(cur);
            return list;
        }

        private string ResolveJava(MinecraftVersion version)
        {
            LastJavaSelection = JavaResolver.Select(_options, version.JavaVersion, version.Id);
            if (!string.IsNullOrEmpty(LastJavaSelection.Warning))
                Console.WriteLine("[Java] " + LastJavaSelection.Warning);
            return LastJavaSelection.Executable;
        }

        /// <summary>最近一次启动所用的 Java 选择结果（含所需版本与提示）。</summary>
        public JavaResolver.JavaSelection LastJavaSelection { get; private set; }

        /// <summary>最近一次启动自动计算的内存建议。</summary>
        public MemoryRecommendation LastMemory { get; private set; }
    }
}