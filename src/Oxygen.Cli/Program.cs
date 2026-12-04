using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Oxygen;
using Oxygen.Authentication;
using Oxygen.Bedrock;
using Oxygen.Loaders;
using Oxygen.Mods;

namespace Oxygen.Cli
{
    internal static class Program
    {
        private class ConsoleProgress : IProgress<string>
        {
            public void Report(string value) => Console.WriteLine(value);
        }

        private static int Main(string[] args)
        {
            try
            {
                return RunAsync(args).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[错误] " + ex.Message);
                return 1;
            }
        }

        private static async Task<int> RunAsync(string[] args)
        {
            if (args.Length == 0)
            {
                PrintUsage();
                return 1;
            }

            var cmd = args[0].ToLowerInvariant();
            var parsed = ParseArgs(args.Skip(1).ToArray());

            var options = new LauncherOptions();
            if (parsed.Has("--dir")) options.MinecraftDirectory = Path.GetFullPath(parsed.Get("--dir"));
            if (parsed.Has("--mirror"))
            {
                var name = parsed.Get("--mirror");
                // custom 源由配置文件的 customMirror 前缀表构建，交给配置加载流程处理
                if (!name.Equals("custom", StringComparison.OrdinalIgnoreCase))
                    options.Mirror = Mirror.FromName(name);
            }
            if (parsed.Has("--java")) options.JavaExecutable = parsed.Get("--java");
            if (parsed.Has("--threads")) options.MaxDownloadThreads = Math.Max(1, parsed.Int("--threads", 4));
            if (parsed.Has("--parallel")) options.MaxParallelDownloads = Math.Max(1, parsed.Int("--parallel", 6));
            if (parsed.Has("--isolate")) options.VersionIsolation = true;
            if (parsed.Has("--no-config")) options.UseConfigFile = false;
            if (parsed.Has("--client-id")) options.AuthClientId = parsed.Get("--client-id");
            if (parsed.Has("--proxy"))
            {
                var v = parsed.Get("--proxy");
                options.Proxy = v.Equals("none", StringComparison.OrdinalIgnoreCase)
                    ? ProxySettings.None()
                    : v.Equals("system", StringComparison.OrdinalIgnoreCase)
                        ? ProxySettings.System()
                        : ProxySettings.Custom(v);
            }
            if (parsed.Has("--relay"))
                options.AuthEndpoints = AuthEndpoints.Default().WithRelay(parsed.Get("--relay"),
                    parsed.Get("--relay-mode") ?? "path");

            var client = new OxygenClient(options);
            var progress = new ConsoleProgress();
            var ct = CancellationToken.None;

            switch (cmd)
            {
                case "list-versions":
                    await ListVersionsAsync(client, parsed, progress, ct);
                    break;

                case "install":
                    await InstallAsync(client, parsed, progress, ct);
                    break;

                case "resolve":
                    await ResolveAsync(client, parsed, progress, ct);
                    break;

                case "launch":
                    await LaunchAsync(client, parsed, progress, ct);
                    break;

                case "loaders":
                    await ListLoadersAsync(client, parsed, progress, ct);
                    break;

                case "install-loader":
                    await InstallLoaderAsync(client, parsed, progress, ct);
                    break;

                case "modrinth":
                    await ModrinthAsync(client, parsed, progress, ct);
                    break;

                case "curseforge":
                    await CurseForgeAsync(client, parsed, progress, ct);
                    break;

                case "modpack":
                    await ModpackAsync(client, parsed, progress, ct);
                    break;

                case "java":
                    JavaInfo(client, parsed);
                    break;

                case "memory":
                    MemoryCommand(client, parsed);
                    break;

                case "crash":
                    CrashCommand(client, parsed);
                    break;

                case "config":
                    ConfigCommand(client, parsed);
                    break;

                case "login":
                    await LoginCommandAsync(client, parsed, progress, ct);
                    break;

                case "logout":
                    client.Logout();
                    Console.WriteLine("已登出，并删除本地保存的账号凭据。");
                    break;

                case "whoami":
                    WhoAmICommand(client, parsed);
                    break;

                case "accounts":
                    AccountsCommand(client, parsed);
                    break;

                case "integrity":
                    await IntegrityCommandAsync(client, parsed, progress, ct);
                    break;

                case "backup":
                    BackupCommand(client, parsed, progress);
                    break;

                case "server":
                    await ServerCommandAsync(client, parsed, progress, ct);
                    break;

                case "mod-update":
                    await ModUpdateCommandAsync(client, parsed, progress, ct);
                    break;

                case "download":
                    await DownloadAsync(client, parsed, progress, ct);
                    break;

                case "instance":
                    await InstanceCommandAsync(client, parsed, progress, ct);
                    break;

                case "preflight":
                    PreflightCommand(client, parsed);
                    break;

                case "mod":
                    ModCommand(client, parsed);
                    break;

                case "java-download":
                    await JavaDownloadAsync(client, parsed, progress, ct);
                    break;

                case "bedrock":
                    await BedrockCommandAsync(client, parsed, progress, ct);
                    break;

                case "authlib":
                    await AuthlibCommandAsync(client, parsed, progress, ct);
                    break;

                case "launch-log":
                    LaunchLogCommand(client, parsed);
                    break;

                case "proxy":
                    ProxyCommand(client, parsed);
                    break;

                case "help":
                case "--help":
                case "-h":
                    PrintUsage();
                    break;

                default:
                    Console.Error.WriteLine("未知命令: " + cmd);
                    PrintUsage();
                    return 1;
            }
            return 0;
        }

        private static void JavaInfo(OxygenClient client, ArgSet a)
        {
            var options = client.Options;

            var runtimes = JavaResolver.Discover(options);
            Console.WriteLine("探测到 " + runtimes.Count + " 个 Java 运行时:");
            foreach (var r in runtimes)
                Console.WriteLine("  Java " + r.MajorVersion + "  " + r.DisplayVersion + "  " + r.Executable);

            var mc = a.Positional(0);
            if (!string.IsNullOrEmpty(mc))
            {
                var sel = JavaResolver.SelectForMc(options, mc);
                Console.WriteLine("版本 " + mc + " 需要 Java " + sel.RequiredMajor);
                Console.WriteLine("选用: " + sel.Executable + "  (Java " + sel.Runtime?.MajorVersion + ", 来源 " + sel.Source + ")");
                if (!string.IsNullOrEmpty(sel.Warning)) Console.WriteLine("提示: " + sel.Warning);
            }
            else
            {
                var sel = JavaResolver.Select(options, null, null);
                Console.WriteLine("默认选用: " + sel.Executable + "  (Java " + sel.Runtime?.MajorVersion + ", 来源 " + sel.Source + ")");
                if (!string.IsNullOrEmpty(sel.Warning)) Console.WriteLine("提示: " + sel.Warning);
            }
        }

        /// <summary>配置文件读写：config show|path|set|get|reset。</summary>
        private static void ConfigCommand(OxygenClient client, ArgSet a)
        {
            var sub = a.Positional(0) ?? "show";
            var path = OxygenConfig.PathFor(client.Options.MinecraftDirectory);

            if (sub == "path")
            {
                Console.WriteLine(path);
                return;
            }

            var cfg = client.Config ?? OxygenConfig.Load(client.Options.MinecraftDirectory, false);
            if (sub == "reset")
            {
                client.ResetConfig();
                Console.WriteLine("已恢复默认配置: " + path);
                return;
            }

            if (sub == "show")
            {
                Console.WriteLine("配置文件: " + path);
                Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(cfg, Newtonsoft.Json.Formatting.Indented));
                return;
            }

            if (sub == "get")
            {
                var key = a.Positional(1);
                if (string.IsNullOrEmpty(key)) throw new ArgumentException("config get <key>");
                Console.WriteLine(ConfigValue(cfg, key) ?? "(未设置)");
                return;
            }

            if (sub == "set")
            {
                var key = a.Positional(1);
                var value = a.Positional(2);
                if (string.IsNullOrEmpty(key)) throw new ArgumentException("config set <key> <value>");

                if (key.Equals("javaByVersion", StringComparison.OrdinalIgnoreCase))
                {
                    // 用法: config set javaByVersion <版本id> <java路径>
                    var ver = a.Positional(2);
                    var javaPath = a.Positional(3);
                    if (string.IsNullOrEmpty(ver) || string.IsNullOrEmpty(javaPath))
                        throw new ArgumentException("config set javaByVersion <版本id> <java路径>");
                    if (cfg.JavaByVersion == null)
                        cfg.JavaByVersion = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    cfg.JavaByVersion[ver] = Path.GetFullPath(javaPath);
                    cfg.Save(client.Options.MinecraftDirectory);
                    Console.WriteLine("已保存 " + ver + " -> " + cfg.JavaByVersion[ver]);
                    Console.WriteLine("配置文件: " + path);
                    return;
                }

                if (!SetConfigValue(cfg, key, value))
                    throw new ArgumentException("未知配置项: " + key +
                        "（可用: downloadSource, customMirror, versionIsolation, javaPath, javaByVersion, javaMajor, curseForgeApiKey, authClientId, maxDownloadThreads, maxParallelDownloads, versionManifestUrl, autoMemory, minMemoryMb, maxMemoryMb）");

                cfg.Save(client.Options.MinecraftDirectory);
                Console.WriteLine("已保存 " + key + " = " + (ConfigValue(cfg, key) ?? "(空)"));
                Console.WriteLine("配置文件: " + path);
                return;
            }

            throw new ArgumentException("config 子命令: show|path|get|set|reset");
        }

        private static string ConfigValue(OxygenConfig cfg, string key)
        {
            switch (key.ToLowerInvariant())
            {
                case "downloadsource": return cfg.DownloadSource;
                case "versionisolation": return cfg.VersionIsolation?.ToString();
                case "javapath": return cfg.JavaPath;
                case "javabyversion": return cfg.JavaByVersion == null || cfg.JavaByVersion.Count == 0
                        ? null : Newtonsoft.Json.JsonConvert.SerializeObject(cfg.JavaByVersion);
                case "javamajor": return cfg.JavaMajor?.ToString();
                case "curseforgeapikey": return cfg.CurseForgeApiKey;
                case "authclientid": return cfg.AuthClientId;
                case "maxdownloadthreads": return cfg.MaxDownloadThreads?.ToString();
                case "maxparalleldownloads": return cfg.MaxParallelDownloads?.ToString();
                case "versionmanifesturl": return cfg.VersionManifestUrl;
                case "automemory": return cfg.AutoMemory?.ToString();
                case "minmemorymb": return cfg.MinMemoryMb?.ToString();
                case "maxmemorymb": return cfg.MaxMemoryMb?.ToString();
                case "proxymode": return cfg.ProxyMode;
                case "proxyurl": return cfg.ProxyUrl;
                case "proxyusername": return cfg.ProxyUsername;
                case "proxybypasslist": return cfg.ProxyBypassList;
                case "authrelaybase": return cfg.AuthRelayBase;
                case "authrelaymode": return cfg.AuthRelayMode;
                case "bedrockmanifesturl": return cfg.BedrockManifestUrl;
                case "bedrocklipurl": return cfg.BedrockLipUrl;
                case "bedrockbloaderurl": return cfg.BedrockBLoaderUrl;
                case "bedrockdirectory": return cfg.BedrockDirectory;
                case "externalauthbase": return cfg.ExternalAuthBase;
                case "authlibinjectorurl": return cfg.AuthlibInjectorUrl;
                case "modupdateprompt": return cfg.ModUpdatePrompt?.ToString();
                case "skipmodupdateprompt": return cfg.SkipModUpdatePrompt.ToString();
                case "autoinstallmoddependencies": return cfg.AutoInstallModDependencies?.ToString();
                case "custommirror": return cfg.CustomMirror == null || cfg.CustomMirror.Count == 0
                        ? null : Newtonsoft.Json.JsonConvert.SerializeObject(cfg.CustomMirror);
                default: return null;
            }
        }

        private static bool SetConfigValue(OxygenConfig cfg, string key, string value)
        {
            var v = value ?? "";
            switch (key.ToLowerInvariant())
            {
                case "downloadsource":
                    cfg.DownloadSource = v;
                    return true;
                case "versionisolation":
                    cfg.VersionIsolation = v.Equals("true", StringComparison.OrdinalIgnoreCase)
                        || v.Equals("1", StringComparison.OrdinalIgnoreCase)
                        || v.Equals("yes", StringComparison.OrdinalIgnoreCase);
                    return true;
                case "javapath":
                    cfg.JavaPath = string.IsNullOrEmpty(v) ? null : Path.GetFullPath(v);
                    return true;
                case "javamajor":
                    {
                        int n;
                        cfg.JavaMajor = int.TryParse(v, out n) && n > 0 ? n : (int?)null;
                        return true;
                    }
                case "curseforgeapikey":
                    cfg.CurseForgeApiKey = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "authclientid":
                    cfg.AuthClientId = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "maxdownloadthreads":
                    {
                        int n;
                        cfg.MaxDownloadThreads = int.TryParse(v, out n) && n > 0 ? n : (int?)null;
                        return true;
                    }
                case "maxparalleldownloads":
                    {
                        int n;
                        cfg.MaxParallelDownloads = int.TryParse(v, out n) && n > 0 ? n : (int?)null;
                        return true;
                    }
                case "versionmanifesturl":
                    cfg.VersionManifestUrl = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "automemory":
                    cfg.AutoMemory = v.Equals("true", StringComparison.OrdinalIgnoreCase)
                        || v.Equals("1", StringComparison.OrdinalIgnoreCase)
                        || v.Equals("yes", StringComparison.OrdinalIgnoreCase);
                    return true;
                case "minmemorymb":
                    {
                        int n;
                        cfg.MinMemoryMb = int.TryParse(v, out n) && n > 0 ? n : (int?)null;
                        return true;
                    }
                case "maxmemorymb":
                    {
                        int n;
                        cfg.MaxMemoryMb = int.TryParse(v, out n) && n > 0 ? n : (int?)null;
                        return true;
                    }
                case "proxymode":
                    cfg.ProxyMode = string.IsNullOrEmpty(v) ? "system" : v.Trim().ToLowerInvariant();
                    return true;
                case "proxyurl":
                    cfg.ProxyUrl = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "proxyusername":
                    cfg.ProxyUsername = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "proxybypasslist":
                    cfg.ProxyBypassList = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "authrelaybase":
                    cfg.AuthRelayBase = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "authrelaymode":
                    cfg.AuthRelayMode = string.IsNullOrEmpty(v) ? null : v.Trim().ToLowerInvariant();
                    return true;
                case "bedrockmanifesturl":
                    cfg.BedrockManifestUrl = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "bedrocklipurl":
                    cfg.BedrockLipUrl = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "bedrockbloaderurl":
                    cfg.BedrockBLoaderUrl = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "bedrockdirectory":
                    cfg.BedrockDirectory = string.IsNullOrEmpty(v) ? null : v;
                    return true;
                case "externalauthbase":
                    cfg.ExternalAuthBase = string.IsNullOrEmpty(v) ? null : v.Trim();
                    return true;
                case "authlibinjectorurl":
                    cfg.AuthlibInjectorUrl = string.IsNullOrEmpty(v) ? null : v.Trim();
                    return true;
                case "modupdateprompt":
                    cfg.ModUpdatePrompt = string.IsNullOrEmpty(v) ? (bool?)null : bool.Parse(v);
                    return true;
                case "skipmodupdateprompt":
                    cfg.SkipModUpdatePrompt = bool.Parse(v);
                    return true;
                case "autoinstallmoddependencies":
                    cfg.AutoInstallModDependencies = string.IsNullOrEmpty(v) ? (bool?)null : bool.Parse(v);
                    return true;
                case "custommirror":
                    {
                        // 用法: config set customMirror https://host=https://mirror
                        // 多个映射用 ; 或 , 分隔，例如 a=b;c=d
                        if (cfg.CustomMirror == null) cfg.CustomMirror = new Dictionary<string, string>();
                        var added = 0;
                        foreach (var pair in v.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            var eq = pair.IndexOf('=');
                            if (eq <= 0) continue;
                            var from = pair.Substring(0, eq).Trim();
                            var to = pair.Substring(eq + 1).Trim();
                            if (from.Length == 0 || to.Length == 0) continue;
                            cfg.CustomMirror[from] = to;
                            added++;
                        }
                        return added > 0;
                    }
                default:
                    return false;
            }
        }

        private static async Task ListVersionsAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var type = a.Positional(0);
            var manifest = await client.Versions.GetManifestAsync(ct);
            var list = manifest.Versions;
            if (!string.IsNullOrEmpty(type)) list = list.Where(v => v.Type == type).ToList();
            foreach (var v in list.Take(200))
                Console.WriteLine($"{v.Id,-20} {v.Type,-8} {v.ReleaseTime}");
        }

        private static async Task InstallAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var id = a.Required(0, "install <mcVersion>");
            await client.InstallAsync(id, downloadAssets: !a.Has("--no-assets"), p, ct);
            Console.WriteLine("已安装: " + id);
        }

        private static async Task ResolveAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var id = a.Required(0, "resolve <versionId>");
            var v = await client.Versions.ResolveAsync(id, saveToDisk: false, p, ct);
            Console.WriteLine($"id: {v.Id}");
            Console.WriteLine($"mainClass: {v.MainClass}");
            Console.WriteLine($"java: {v.JavaVersion?.MajorVersion} ({v.JavaVersion?.Component})");
            Console.WriteLine($"assets: {v.AssetIndex?.Id}");
            Console.WriteLine($"libraries: {v.Libraries?.Count}");
            Console.WriteLine($"client url: {v.Downloads?.Client?.Url}");
            Console.WriteLine($"clientJarVersionId: {v.ClientJarVersionId}");
            Console.WriteLine($"game args: {v.Arguments?.Game?.Count}  jvm args: {v.Arguments?.Jvm?.Count}  legacyArgs: {v.MinecraftArguments != null}");
        }

        private static async Task LaunchAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var id = a.Required(0, "launch <versionId>");
            var settings = new LaunchSettings
            {
                VersionId = id,
                PlayerName = a.Get("--player") ?? "Player",
                Uuid = a.Get("--uuid") ?? "00000000000000000000000000000000",
                AccessToken = "0",
                MinMemoryMb = a.Int("--xms", 0),
                MaxMemoryMb = a.Int("--ram", 0),
                Width = a.IntOrNull("--width"),
                Height = a.IntOrNull("--height"),
                ExtraJvmArgs = a.Get("--jvm-args"),
                ExtraGameArgs = a.Get("--game-args")
            };

            if (a.Has("--account"))
            {
                var account = await client.LoginSilentAsync(ct);
                account.ApplyTo(settings, id);
                p.Report("使用账号: " + account.Name + " (" + (account.IsOffline ? "离线" : "正版") + ")");
            }

            var session = await client.LaunchGameAsync(settings, downloadAssets: !a.Has("--no-assets"), p, ct);
            Console.WriteLine("游戏已启动 (PID " + session.Process.Id + ")，运行日志: " + session.LogPath);

            if (a.Has("--json"))
            {
                var report = session.WaitForExit();
                Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(report, Newtonsoft.Json.Formatting.Indented));
                return;
            }

            session.OutputReceived += line => Console.WriteLine(line);
            var result = session.WaitForExit();
            Console.WriteLine();
            Console.WriteLine("==== " + result.Summary + " ====");
            Console.WriteLine(result.ToText());
        }

        /// <summary>登录：默认微软设备码流程；--offline &lt;名字&gt; 离线登录；--silent 用已保存账号静默续期。</summary>
        private static async Task LoginCommandAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var offlineName = a.Get("--offline");
            if (!string.IsNullOrEmpty(offlineName))
            {
                var offline = client.LoginOffline(offlineName);
                Console.WriteLine("离线登录完成");
                Console.WriteLine(offline.ToText());
                Console.WriteLine("账号文件: " + client.Accounts.Path);
                return;
            }

            var externalName = a.Get("--external");
            if (!string.IsNullOrEmpty(externalName))
            {
                var password = a.Get("--password") ?? Environment.GetEnvironmentVariable("OXYGEN_EXTERNAL_PASSWORD") ?? "";
                var baseUrl = a.Get("--auth-base") ?? client.Config?.ExternalAuthBase;
                if (string.IsNullOrWhiteSpace(baseUrl))
                {
                    Console.Error.WriteLine("缺少外置登录地址：请用 --auth-base 指定，或先执行 config set externalAuthBase <url>");
                    return;
                }
                var external = await client.LoginExternalAsync(externalName, password, baseUrl, ct);
                Console.WriteLine("外置登录成功");
                Console.WriteLine(external.ToText());
                Console.WriteLine("账号文件: " + client.Accounts.Path);
                return;
            }

            if (a.Has("--silent"))
            {
                var silent = await client.LoginSilentAsync(ct);
                Console.WriteLine("静默登录成功");
                Console.WriteLine(silent.ToText());
                Console.WriteLine("账号文件: " + client.Accounts.Path);
                return;
            }

            if (a.Has("--remote"))
            {
                var code = a.Get("--code");
                if (string.IsNullOrEmpty(code))
                {
                    var session = client.StartRemoteConnectLogin(openBrowser: !a.Has("--no-browser"));
                    Console.WriteLine("远程连接登录（第二种方式）");
                    Console.WriteLine(session.ToText());
                    Console.WriteLine(session.BrowserOpened ? "已尝试打开浏览器。" : "未能自动打开浏览器，请手动复制上面的地址。");
                    Console.WriteLine("登录完成后，把浏览器地址栏的完整地址（含 code=…）粘贴到这里并回车：");
                    code = Console.ReadLine();
                }

                var remote = await client.CompleteRemoteConnectLoginAsync(code, ct);
                Console.WriteLine();
                Console.WriteLine("登录成功");
                Console.WriteLine(remote.ToText());
                Console.WriteLine("账号文件: " + client.Accounts.Path);
                return;
            }

            var challenge = await client.StartMicrosoftLoginAsync(ct);
            Console.WriteLine("请在浏览器打开: " + challenge.VerificationUri);
            Console.WriteLine("并输入代码: " + challenge.UserCode);
            if (!string.IsNullOrEmpty(challenge.Message)) Console.WriteLine(challenge.Message);
            Console.WriteLine("（" + challenge.ExpiresInSeconds + " 秒内有效，每 " + challenge.IntervalSeconds + " 秒轮询一次）");

            var account = await client.CompleteMicrosoftLoginAsync(challenge, p, ct);
            Console.WriteLine();
            Console.WriteLine("登录成功");
            Console.WriteLine(account.ToText());
            Console.WriteLine("账号文件: " + client.Accounts.Path);
        }

        private static void WhoAmICommand(OxygenClient client, ArgSet a)
        {
            var account = client.CurrentAccount ?? client.Accounts.Load();
            if (account == null)
            {
                Console.WriteLine("当前未登录。");
                return;
            }
            if (a.Has("--json"))
                Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(account, Newtonsoft.Json.Formatting.Indented));
            else
                Console.WriteLine(account.ToText());
            Console.WriteLine("账号文件: " + client.Accounts.Path);
        }

        private static void MemoryCommand(OxygenClient client, ArgSet a)
        {
            var id = a.Positional(0) ?? "";
            var rec = client.RecommendMemory(id, a.Get("--java"));
            if (a.Has("--json"))
            {
                Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(rec, Newtonsoft.Json.Formatting.Indented));
                return;
            }
            Console.WriteLine(rec.ToText());
        }

        private static void CrashCommand(OxygenClient client, ArgSet a)
        {
            var id = a.Required(0, "crash <versionId> [--log 日志文件]");
            var logPath = a.Get("--log");
            DiagnosisResult diag;

            if (!string.IsNullOrEmpty(logPath))
            {
                var lines = File.Exists(logPath) ? GameLogs.ReadTail(logPath, 4000) : new List<string>();
                var gameDir = client.Options.GameDir(id);
                var ctx = new CrashContext
                {
                    VersionId = id,
                    GameDir = gameDir,
                    LogPath = logPath,
                    RequiredJava = JavaResolver.RequiredMajorForMc(id)
                };
                diag = CrashAnalyzer.Analyze(lines, ctx);
                var report = GameLogs.ExportReport(gameDir, logPath, diag, ctx, client.Options, lines);
                diag.ReportPath = report;
            }
            else
            {
                diag = client.AnalyzeLastCrash(id);
                diag.ReportPath = client.ExportLastCrashReport(id);
            }

            if (a.Has("--json"))
            {
                Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(diag, Newtonsoft.Json.Formatting.Indented));
                return;
            }
            Console.WriteLine(diag.ToText());
        }

        private static async Task ListLoadersAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var mc = a.Required(0, "loaders <mcVersion>");
            foreach (var type in new[] { LoaderType.Fabric, LoaderType.Quilt })
            {
                try
                {
                    var versions = await client.Loaders.GetLoaderVersionsAsync(type, mc, ct);
                    Console.WriteLine($"{type}: {string.Join(", ", versions.Take(15))}");
                }
                catch (Exception ex) { Console.WriteLine($"{type}: 查询失败 - {ex.Message}"); }
            }
        }

        private static async Task InstallLoaderAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var loaderName = a.Required(0, "install-loader <fabric|quilt|forge|neoforge|optifine>");
            var mc = a.Required(1, "install-loader <loader> <mcVersion> [loaderVersion]");
            var version = a.Positional(2);
            LoaderType type;
            if (!Enum.TryParse(loaderName, true, out type)) throw new ArgumentException("未知加载器: " + loaderName);

            var versionId = await client.Loaders.InstallAsync(type, mc, version, p, ct);
            Console.WriteLine("加载器已安装，可启动版本: " + versionId);
        }

        private static async Task ModrinthAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var sub = a.Positional(0) ?? "search";
            var loader = a.Get("--loader");
            var game = a.Get("--game");
            var type = a.Get("--type");

            if (sub == "search")
            {
                var query = a.Positional(1) ?? "";
                var loaders = loader?.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                var games = game?.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                var hits = await client.Modrinth.SearchAsync(query, type, loaders, games,
                    a.Get("--sort"), a.Int("--offset", 0), a.Int("--limit", 20), ct);

                if (a.Has("--json"))
                {
                    Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(hits, Newtonsoft.Json.Formatting.Indented));
                    return;
                }

                foreach (var h in hits)
                {
                    Console.WriteLine(h.Title + "  [" + h.ProjectType + "]  " + h.Slug);
                    Console.WriteLine("  简介: " + h.Description);
                    Console.WriteLine("  版本: " + h.VersionRangeShort + "   加载器: " + (string.IsNullOrEmpty(h.Loaders) ? "无" : h.Loaders) +
                                      "   发布: " + h.PublishedText + "   下载: " + h.Downloads);
                    Console.WriteLine("  图标: " + (h.IconUrl ?? "(无)"));
                }
                Console.WriteLine("共 " + hits.Count + " 条");
            }
            else if (sub == "info")
            {
                var slug = a.Required(1, "modrinth info <slug|id>");
                var info = await client.Modrinth.GetProjectInfoAsync(slug, loader, game, ct);
                if (a.Has("--json"))
                {
                    Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(info, Newtonsoft.Json.Formatting.Indented));
                    return;
                }
                Console.WriteLine(info.ToText());
            }
            else if (sub == "versions")
            {
                var slug = a.Required(1, "modrinth versions <slug|id>");
                var versions = await client.Modrinth.GetVersionsAsync(slug, loader, game, ct);
                if (a.Has("--json"))
                {
                    Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(versions, Newtonsoft.Json.Formatting.Indented));
                    return;
                }
                foreach (var v in versions.Take(50))
                    Console.WriteLine(v.VersionNumber + "  [" + v.VersionType + "]  " + v.VersionRangeShort +
                                      "  " + v.LoadersText + "  " + v.PublishedText + "  id=" + v.Id);
                Console.WriteLine("共 " + versions.Count + " 个版本");
            }
            else if (sub == "install")
            {
                var slug = a.Positional(1);
                if (string.IsNullOrEmpty(slug)) throw new ArgumentException("modrinth install <slug|id>");
                var dest = await client.Modrinth.InstallAsync(slug, loader, game, a.Get("--version"), p, ct);
                Console.WriteLine("已下载到: " + dest);
            }
            else throw new ArgumentException("modrinth 子命令: search|info|versions|install");
        }

        private static async Task CurseForgeAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var cf = client.CurseForge;
            var sub = a.Positional(0);
            if (sub == "search")
            {
                var query = a.Positional(1);
                if (string.IsNullOrEmpty(query)) throw new ArgumentException("curseforge search <query>");
                var hits = await cf.SearchAsync(query, a.Get("--game"), a.Get("--loaderType"), 20, ct);
                foreach (var h in hits)
                    Console.WriteLine($"{h.Name}  id={h.Id}  下载 {h.DownloadCount}");
            }
            else if (sub == "install")
            {
                long modId = long.Parse(a.Required(1, "curseforge install <modId> <fileId>"));
                long fileId = long.Parse(a.Required(2, "curseforge install <modId> <fileId>"));
                var dest = await cf.InstallAsync(modId, fileId, p, ct);
                Console.WriteLine("已下载到: " + dest);
            }
            else throw new ArgumentException("curseforge 子命令: search|install");
        }

        private static async Task ModpackAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var packFile = a.Required(0, "modpack <file.mrpack|file.zip>");
            var instanceDir = a.Get("--instance")
                ?? Path.Combine(client.Options.ModpacksDir, Path.GetFileNameWithoutExtension(packFile));
            var info = await client.Modpacks.InstallAsync(packFile, instanceDir, p, ct);
            Console.WriteLine($"整合包: {info.Name}  MC {info.MinecraftVersion}  {info.Loader} {info.LoaderVersion}");
            Console.WriteLine("实例目录: " + info.InstanceDir);
        }

        private static async Task DownloadAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var url = a.Required(0, "download <url> <dest>");
            var dest = a.Required(1, "download <url> <dest>");
            var sw = Stopwatch.StartNew();
            long lastBytes = 0;
            long lastTick = 0;
            client.Downloader.Progress = new Progress<KeyValuePair<long, long>>(kv =>
            {
                var ms = sw.ElapsedMilliseconds;
                if (ms - lastTick < 400) return;
                var speed = (kv.Key - lastBytes) / Math.Max(1, ms - lastTick) * 1000.0 / 1024.0 / 1024.0;
                lastBytes = kv.Key;
                lastTick = ms;
                var pct = kv.Value > 0 ? kv.Key * 100.0 / kv.Value : 0;
                Console.Write("\r进度 " + pct.ToString("F1") + "%  " + (kv.Key / 1048576.0).ToString("F1") + "/" + (kv.Value / 1048576.0).ToString("F1") + " MB  " + speed.ToString("F2") + " MB/s    ");
            });
            await client.Downloader.DownloadAsync(url, dest, null, ct);
            Console.WriteLine();
            Console.WriteLine("用时 " + sw.Elapsed.TotalSeconds.ToString("F1") + "s");
            Console.WriteLine("已下载: " + dest);
        }

        private static async Task InstanceCommandAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var sub = (a.Positional(0) ?? "list").ToLowerInvariant();
            switch (sub)
            {
                case "list":
                    {
                        var list = client.Instances.List();
                        if (list.Count == 0) { Console.WriteLine("暂无实例（instance create <名称> <版本>）"); break; }
                        Console.WriteLine("共 " + list.Count + " 个实例:");
                        foreach (var inst in list)
                        {
                            var last = inst.Config.LastPlayed.HasValue
                                ? inst.Config.LastPlayed.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                                : "从未";
                            Console.WriteLine("  " + inst.Id +
                                              (inst.Name != inst.Id ? "（" + inst.Name + "）" : "") +
                                              "  [" + inst.Config.VersionId + "/" + inst.Config.Loader +
                                              "]  Java: " + (inst.Config.JavaPath ?? "自动") +
                                              "  上次游玩: " + last);
                        }
                        break;
                    }

                case "create":
                    {
                        var name = a.Positional(1) ?? a.Required(1, "instance create <名称> <版本> [--loader fabric] [--loader-version x]");
                        var version = a.Required(2, "instance create <名称> <版本>");
                        var inst = client.Instances.Create(name, version, a.Get("--loader") ?? "vanilla", a.Get("--loader-version"));
                        Console.WriteLine("已创建实例: " + inst.Id + "（目录 " + inst.Directory + "）");
                        break;
                    }

                case "delete":
                    {
                        var id = a.Required(1, "instance delete <id> [--permanent]");
                        if (a.Has("--permanent"))
                            Console.WriteLine(client.Instances.Delete(id, true) ? "已永久删除实例 " + id : "删除失败或实例不存在: " + id);
                        else
                            Console.WriteLine(client.Instances.Delete(id)
                                ? "已把实例 " + id + " 移入回收站（instance trash restore 可还原）"
                                : "删除失败或实例不存在: " + id);
                        break;
                    }

                case "rename":
                    {
                        var id = a.Required(1, "instance rename <id> <新名称>");
                        var newName = a.Required(2, "instance rename <id> <新名称>");
                        var inst = client.Instances.Get(id);
                        if (inst == null) { Console.Error.WriteLine("实例不存在: " + id); break; }
                        inst.Rename(newName);
                        Console.WriteLine("已重命名为 " + inst.Name + "（" + inst.Id + "）");
                        break;
                    }

                case "trash":
                    {
                        var action = (a.Positional(1) ?? "list").ToLowerInvariant();
                        switch (action)
                        {
                            case "list":
                                {
                                    var entries = client.Instances.ListTrash();
                                    if (entries.Count == 0) { Console.WriteLine("回收站为空"); break; }
                                    Console.WriteLine("回收站共 " + entries.Count + " 项:");
                                    foreach (var e in entries) Console.WriteLine("  " + e.ToText());
                                    break;
                                }
                            case "restore":
                                {
                                    var key = a.Required(2, "instance trash restore <名称或目录名> [新名称]");
                                    var inst = client.Instances.RestoreFromTrash(key, a.Positional(3));
                                    Console.WriteLine("已还原为实例 " + inst.Id + "（" + inst.Name + "）");
                                    break;
                                }
                            case "empty":
                                Console.WriteLine("已清空回收站，移除 " + client.Instances.EmptyTrash() + " 项");
                                break;
                            case "purge":
                                {
                                    var days = int.Parse(a.Required(2, "instance trash purge <天数>"));
                                    Console.WriteLine("已清理 " + client.Instances.PurgeTrash(days) + " 项超过 " + days + " 天的回收站条目");
                                    break;
                                }
                            default:
                                Console.Error.WriteLine("未知子命令: instance trash " + action +
                                                        "（可用 list/restore/empty/purge）");
                                break;
                        }
                        break;
                    }

                case "duplicate":
                    {
                        var id = a.Required(1, "instance duplicate <id> [新名称]");
                        var inst = client.Instances.Duplicate(id, a.Positional(2));
                        Console.WriteLine("已复制为实例: " + inst.Id);
                        break;
                    }

                case "info":
                    {
                        var id = a.Required(1, "instance info <id>");
                        var inst = client.Instances.Get(id);
                        if (inst == null) { Console.Error.WriteLine("实例不存在: " + id); break; }
                        Console.WriteLine("实例 " + inst.Id + "（" + inst.Name + "）");
                        Console.WriteLine("  版本: " + inst.Config.VersionId + "  加载器: " + inst.Config.Loader + " " + inst.Config.LoaderVersion);
                        Console.WriteLine("  Java: " + (inst.Config.JavaPath ?? "自动探测"));
                        Console.WriteLine("  JVM 参数: " + (inst.Config.JvmArgs ?? "(空)"));
                        Console.WriteLine("  环境变量: " + (inst.Config.Environment == null || inst.Config.Environment.Count == 0
                            ? "(空)" : string.Join(", ", inst.Config.Environment.Select(kv => kv.Key + "=" + kv.Value))));
                        Console.WriteLine("  内存: " + (inst.Config.MaxMemoryMb > 0 ? inst.Config.MaxMemoryMb + " MB" : "自动"));
                        Console.WriteLine("  目录: " + inst.Directory);
                        break;
                    }

                case "set":
                    {
                        var id = a.Required(1, "instance set <id> <key> <value>");
                        var key = a.Required(2, "instance set <id> <key> <value>");
                        var value = a.Required(3, "instance set <id> <key> <value>");
                        var inst = client.Instances.Get(id);
                        if (inst == null) { Console.Error.WriteLine("实例不存在: " + id); break; }
                        switch (key.ToLowerInvariant())
                        {
                            case "java": inst.Config.JavaPath = value; break;
                            case "jvmargs": inst.Config.JvmArgs = value; break;
                            case "gameargs": inst.Config.GameArgs = value; break;
                            case "maxmemory": inst.Config.MaxMemoryMb = int.Parse(value); break;
                            case "minmemory": inst.Config.MinMemoryMb = int.Parse(value); break;
                            case "preflight": inst.Config.Preflight = value; break;
                            case "integrity": inst.Config.IntegrityCheck = bool.Parse(value); break;
                            case "integrity-repair": inst.Config.IntegrityRepair = bool.Parse(value); break;
                            case "mod-update-check": inst.Config.ModUpdateCheck = bool.Parse(value); break;
                            case "auto-deps": inst.Config.AutoInstallDependencies = bool.Parse(value); break;
                            case "loader": inst.Config.Loader = value; break;
                            case "loader-version": inst.Config.LoaderVersion = value; break;
                            case "env":
                                {
                                    var parts = value.Split(new[] { '=' }, 2);
                                    if (parts.Length != 2) { Console.Error.WriteLine("env 格式应为 KEY=VALUE"); break; }
                                    if (inst.Config.Environment == null) inst.Config.Environment = new Dictionary<string, string>();
                                    inst.Config.Environment[parts[0]] = parts[1];
                                    break;
                                }
                            case "unset-env":
                                if (inst.Config.Environment != null) inst.Config.Environment.Remove(value);
                                break;
                            default:
                                Console.Error.WriteLine("未知键: " + key + "（可用 java/jvmargs/gameargs/maxmemory/minmemory/preflight/loader/loader-version/env/unset-env）");
                                break;
                        }
                        inst.Save();
                        Console.WriteLine("已更新实例 " + id);
                        break;
                    }

                case "export":
                    {
                        var id = a.Required(1, "instance export <id> [输出zip路径]");
                        var result = client.ExportInstance(id, a.Positional(2), p);
                        Console.WriteLine(result.ToText());
                        break;
                    }

                case "import":
                    {
                        var path = a.Required(1, "instance import <zip路径> [新名称]");
                        var inst = client.ImportInstance(path, a.Positional(2), p);
                        Console.WriteLine("已导入实例: " + inst.Id + "（" + inst.Name + "，目录 " + inst.Directory + "）");
                        break;
                    }

                case "export-mrpack":
                    {
                        var id = a.Required(1, "instance export-mrpack <id> [输出.mrpack路径] [--summary 简介]");
                        var result = await client.ExportInstanceAsMrpackAsync(id, a.Positional(2), a.Get("--summary"), p, ct)
                            .ConfigureAwait(false);
                        Console.WriteLine(result.ToText());
                        break;
                    }

                case "launch":
                    {
                        var id = a.Required(1, "instance launch <id>");
                        var session = await client.LaunchInstanceAsync(id, null, !a.Has("--no-assets"), p, ct).ConfigureAwait(false);
                        Console.WriteLine("已启动，退出码 " + session.ExitCode + "，日志: " + session.LogPath);
                        break;
                    }

                default:
                    Console.Error.WriteLine("未知子命令: instance " + sub);
                    break;
            }
        }

        private static void PreflightCommand(OxygenClient client, ArgSet a)
        {
            var target = a.Positional(0);
            if (string.IsNullOrEmpty(target))
            {
                Console.Error.WriteLine("用法: preflight <实例id | 游戏目录>");
                return;
            }
            var inst = client.Instances.Get(target);
            var result = inst != null
                ? ModPreflight.Run(client.Options, inst.EffectiveModsDir(client.Options), inst.Config.Loader)
                : ModPreflight.Run(client.Options, target);
            Console.WriteLine(result.ToText());
        }

        private static void ModCommand(OxygenClient client, ArgSet a)
        {
            var action = (a.Positional(0) ?? "list").ToLowerInvariant();
            var target = a.Positional(1);
            if (string.IsNullOrEmpty(target))
            {
                Console.Error.WriteLine("用法: mod <list|enable|disable|enable-all|disable-all> <实例id 或 mods 目录> [文件名]");
                return;
            }

            var inst = client.Instances.Get(target);
            var modsDir = inst != null ? inst.EffectiveModsDir(client.Options) : target;
            if (Directory.Exists(modsDir) && !Directory.GetFiles(modsDir, "*.jar*", SearchOption.TopDirectoryOnly).Any())
            {
                var nested = Path.Combine(modsDir, "mods");
                if (Directory.Exists(nested)) modsDir = nested;
            }
            if (!Directory.Exists(modsDir))
            {
                Console.Error.WriteLine("mods 目录不存在: " + modsDir);
                return;
            }

            switch (action)
            {
                case "list":
                    {
                        var mods = ModToggle.List(modsDir);
                        if (mods.Count == 0) { Console.WriteLine("mods 目录中没有 Mod: " + modsDir); break; }
                        var enabled = mods.Count(m => m.Enabled);
                        Console.WriteLine("共 " + mods.Count + " 个 Mod（启用 " + enabled + "，禁用 " + (mods.Count - enabled) + "）:");
                        foreach (var m in mods) Console.WriteLine("  " + m.ToText());
                        break;
                    }
                case "enable":
                case "disable":
                    {
                        var file = a.Required(2, "mod " + action + " <实例id 或 mods 目录> <文件名>");
                        var ok = ModToggle.SetEnabled(modsDir, file, action == "enable");
                        Console.WriteLine(ok
                            ? "已" + (action == "enable" ? "启用 " : "禁用 ") + Path.GetFileName(file)
                            : "未找到 Mod 文件: " + file);
                        break;
                    }
                case "enable-all":
                    Console.WriteLine("已启用 " + ModToggle.EnableAll(modsDir) + " 个 Mod");
                    break;
                case "disable-all":
                    Console.WriteLine("已禁用 " + ModToggle.DisableAll(modsDir) + " 个 Mod");
                    break;
                default:
                    Console.Error.WriteLine("未知子命令: mod " + action +
                                            "（可用 list/enable/disable/enable-all/disable-all）");
                    break;
            }
        }

        private static bool SameBedrockAccount(BedrockAccount a, BedrockAccount b)
        {
            if (a == null || b == null) return false;
            if (!string.IsNullOrEmpty(a.Xuid) && !string.IsNullOrEmpty(b.Xuid))
                return string.Equals(a.Xuid, b.Xuid, StringComparison.OrdinalIgnoreCase);
            return string.Equals(a.Gamertag, b.Gamertag, StringComparison.OrdinalIgnoreCase);
        }

        private static async Task JavaDownloadAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var major = a.Int("--major", 0);
            if (major <= 0)
            {
                var arg = a.Positional(0);
                int.TryParse(arg, out major);
            }
            if (major <= 0)
            {
                Console.Error.WriteLine("用法: java-download --major 21（或 java-download 21）");
                return;
            }
            var result = await client.Java.EnsureAsync(major, p, ct).ConfigureAwait(false);
            Console.WriteLine(result.ToText());
        }

        private static async Task BedrockCommandAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var sub = (a.Positional(0) ?? "list").ToLowerInvariant();
            switch (sub)
            {
                case "list":
                    {
                        var manifest = await client.Bedrock.GetManifestAsync(p, ct).ConfigureAwait(false);
                        Console.WriteLine("基岩版清单: " + manifest.Versions.Count + " 个版本，最新正式版 " + (manifest.LatestRelease ?? "?"));
                        foreach (var v in manifest.Versions.Take(20))
                            Console.WriteLine("  " + v.Version + "  " + v.Type);
                        break;
                    }

                case "install":
                    {
                        var ver = a.Required(1, "bedrock install <版本号>");
                        var installed = await client.Bedrock.InstallByVersionAsync(ver, p, ct).ConfigureAwait(false);
                        Console.WriteLine("已安装基岩版 " + installed.Version + " 到 " + installed.InstallDirectory);
                        break;
                    }

                case "import-store":
                    {
                        var dir = a.Required(1, "bedrock import-store <商店版安装目录> [版本号]");
                        var imported = client.Bedrock.ImportStore(dir, a.Positional(2));
                        Console.WriteLine("已导入商店版 " + imported.Version + "：" + imported.InstallDirectory);
                        break;
                    }

                case "detect":
                    {
                        var list = client.Bedrock.DetectStoreInstallations();
                        if (list.Count == 0)
                        {
                            Console.WriteLine("未扫描到商店版（WindowsApps 通常禁止枚举）。");
                            Console.WriteLine("可手动指定路径: bedrock import-store \"C:\\Program Files\\WindowsApps\\Microsoft.MinecraftUWP_...\"");
                            break;
                        }
                        foreach (var v in list)
                            Console.WriteLine("  发现商店版 " + v.Version + "  [" + v.PackageKind + "]  " + v.InstallDirectory);
                        break;
                    }

                case "detect-packages":
                    {
                        var packages = client.Bedrock.DetectPackages();
                        if (packages.Count == 0) { Console.WriteLine("未检测到 Microsoft.Minecraft* 的 Appx 包"); break; }
                        foreach (var pk in packages)
                            Console.WriteLine("  " + pk.ToText() + (pk.CanActivate ? "  （可 UWP 激活）" : ""));
                        break;
                    }

                case "manifest-refresh":
                    {
                        var manifest = await client.Bedrock.RefreshManifestAsync(p, ct).ConfigureAwait(false);
                        Console.WriteLine("清单已刷新: " + manifest.Versions.Count + " 个版本，最新正式版 " +
                                          (manifest.LatestRelease ?? "?") + "，缓存: " + client.Bedrock.Versions.Store.ManifestPath);
                        break;
                    }

                case "import-instance":
                    {
                        var path = a.Required(1, "bedrock import-instance <安装包> <实例名> [版本号]");
                        var name = a.Required(2, "bedrock import-instance <安装包> <实例名> [版本号]");
                        var instance = client.Bedrock.ImportPackageToInstance(path, name, a.Positional(3), p);
                        Console.WriteLine("已创建隔离实例 " + instance.Id + "（" + instance.Version + "）：" + instance.InstallDirectory);
                        break;
                    }

                case "deploy-loader":
                    {
                        var key = a.Required(1, "bedrock deploy-loader <版本号或实例名> [--loader levi|bloader] [--loader-version x]");
                        var list = client.Bedrock.ListInstalled();
                        var target = list.Find(v => string.Equals(v.Id, key, StringComparison.OrdinalIgnoreCase))
                                     ?? list.Find(v => string.Equals(v.Version, key, StringComparison.OrdinalIgnoreCase));
                        if (target == null) { Console.Error.WriteLine("未安装基岩版 " + key); break; }

                        var loader = a.Get("--loader") ?? "levi";
                        var kind = loader.Equals("bloader", StringComparison.OrdinalIgnoreCase)
                            ? BedrockLoaderKind.BLoader
                            : BedrockLoaderKind.LeviLamina;
                        var options = new BedrockLoaderOptions
                        {
                            Kind = kind,
                            Version = a.Get("--loader-version"),
                            AllowNetwork = !a.Has("--no-network"),
                            LipUrl = a.Get("--lip-url"),
                            BLoaderUrl = a.Get("--bloader-url")
                        };
                        var result = client.Bedrock.DeployLoader(target, options, p, ct);
                        Console.WriteLine(result.ToText());
                        Console.WriteLine("  启动程序: " + result.LaunchExecutable);
                        Console.WriteLine("  备份目录: " + result.BackupDirectory);
                        break;
                    }

                case "install-package":
                    {
                        var path = a.Required(1, "bedrock install-package <本地 .msix/.appx/.msixbundle/.zip> [版本号]");
                        var installed = client.Bedrock.InstallFromPackage(path, a.Positional(2), p);
                        Console.WriteLine("已安装基岩版 " + installed.Version + " 到 " + installed.InstallDirectory);
                        break;
                    }

                case "install-url":
                    {
                        var url = a.Required(1, "bedrock install-url <安装包直链> [版本号]");
                        var installed = await client.Bedrock.InstallFromUrlAsync(url, a.Positional(2), a.Get("--sha256"), p, ct)
                            .ConfigureAwait(false);
                        Console.WriteLine("已安装基岩版 " + installed.Version + " 到 " + installed.InstallDirectory);
                        break;
                    }

                case "ping":
                    {
                        var addresses = a.Positionals.Skip(1).ToList();
                        if (addresses.Count == 0)
                        {
                            Console.Error.WriteLine("用法: bedrock ping <地址[:端口]> [更多地址...]");
                            break;
                        }
                        var statuses = await client.PingBedrockServersAsync(addresses, 3000, ct).ConfigureAwait(false);
                        foreach (var s in statuses) Console.WriteLine("  " + s.ToText());
                        break;
                    }

                case "installed":
                    {
                        var list = client.Bedrock.ListInstalled();
                        if (list.Count == 0) { Console.WriteLine("暂无已安装的基岩版"); break; }
                        foreach (var v in list)
                            Console.WriteLine("  " + v.Version + "  " + v.Type + (v.FromStore ? "（商店版）" : "") + "  " + v.InstallDirectory);
                        break;
                    }

                case "login":
                    {
                        var token = a.Get("--msa-token");
                        if (string.IsNullOrEmpty(token))
                        {
                            Console.Error.WriteLine("需要 --msa-token <微软访问令牌>（先用 Java 版 login 获取，再传入）");
                            break;
                        }
                        var cred = await client.Bedrock.LoginAsync(token, null, ct).ConfigureAwait(false);
                        Console.WriteLine(cred.ToText());
                        break;
                    }

                case "login-device":
                    {
                        var cred = await client.Bedrock.Accounts.LoginAsync(p, ct).ConfigureAwait(false);
                        Console.WriteLine("登录成功: " + cred.ToText());
                        break;
                    }

                case "account":
                    {
                        var account = client.Bedrock.Accounts.LoadAccount();
                        if (account == null) { Console.WriteLine("未登录基岩版账号"); break; }
                        Console.WriteLine(account.ToText());
                        var cred = await client.Bedrock.Accounts.EnsureCredentialsAsync(account, false, p, ct)
                            .ConfigureAwait(false);
                        Console.WriteLine("票据有效: " + cred.ToText());
                        break;
                    }

                case "accounts":
                    {
                        var action = (a.Positional(1) ?? "list").ToLowerInvariant();
                        var svc = client.Bedrock.Accounts;
                        switch (action)
                        {
                            case "list":
                                {
                                    var all = svc.LoadAllAccounts();
                                    if (all.Count == 0) { Console.WriteLine("未登录基岩版账号"); break; }
                                    var active = svc.LoadAccount();
                                    Console.WriteLine("基岩版账号共 " + all.Count + " 个:");
                                    foreach (var acc in all)
                                        Console.WriteLine("  " + acc.ToText() +
                                                          (active != null && SameBedrockAccount(acc, active) ? "  [当前]" : ""));
                                    break;
                                }
                            case "switch":
                                {
                                    var key = a.Required(2, "bedrock accounts switch <Gamertag 或 XUID>");
                                    Console.WriteLine(svc.SwitchAccount(key) ? "已切换当前基岩版账号: " + key : "未找到账号: " + key);
                                    break;
                                }
                            case "remove":
                                {
                                    var key = a.Required(2, "bedrock accounts remove <Gamertag 或 XUID>");
                                    Console.WriteLine(svc.RemoveAccount(key) ? "已删除基岩版账号: " + key : "未找到账号: " + key);
                                    break;
                                }
                            case "clear":
                                svc.LogoutAll();
                                Console.WriteLine("已清除全部基岩版账号与票据缓存");
                                break;
                            default:
                                Console.Error.WriteLine("未知子命令: bedrock accounts " + action +
                                                        "（可用 list/switch/remove/clear）");
                                break;
                        }
                        break;
                    }

                case "servers":
                    {
                        var action = (a.Positional(1) ?? "list").ToLowerInvariant();
                        var servers = client.Bedrock.Servers;
                        switch (action)
                        {
                            case "list":
                                Console.WriteLine(servers.ToText());
                                break;
                            case "add":
                                {
                                    var address = a.Required(2, "bedrock servers add <地址[:端口]> [名称] [--notes 备注]");
                                    var entry = servers.Add(a.Positional(3), address, a.Get("--notes"));
                                    Console.WriteLine("已添加服务器: " + entry.DisplayName + "  " + entry.Address);
                                    break;
                                }
                            case "remove":
                                {
                                    var key = a.Required(2, "bedrock servers remove <地址或名称>");
                                    Console.WriteLine(servers.Remove(key) ? "已删除服务器: " + key : "未找到服务器: " + key);
                                    break;
                                }
                            case "rename":
                                {
                                    var key = a.Required(2, "bedrock servers rename <地址或名称> <新名称>");
                                    var newName = a.Required(3, "bedrock servers rename <地址或名称> <新名称>");
                                    Console.WriteLine(servers.Rename(key, newName) ? "已重命名为 " + newName : "未找到服务器: " + key);
                                    break;
                                }
                            case "ping":
                                {
                                    var results = await client.Bedrock.PingSavedServersAsync(3000, ct).ConfigureAwait(false);
                                    if (results.Count == 0) { Console.WriteLine("服务器列表为空（bedrock servers add <地址>）"); break; }
                                    foreach (var r in results) Console.WriteLine("  " + r.ToText());
                                    break;
                                }
                            default:
                                Console.Error.WriteLine("未知子命令: bedrock servers " + action +
                                                        "（可用 list/add/remove/rename/ping）");
                                break;
                        }
                        break;
                    }

                case "logout":
                    {
                        client.Bedrock.Accounts.Logout();
                        Console.WriteLine("已清除基岩版账号与票据缓存");
                        break;
                    }

                case "launch":
                    {
                        var ver = a.Required(1, "bedrock launch <版本号> [--silent]");
                        var list = client.Bedrock.ListInstalled();
                        var target = list.Find(v => string.Equals(v.Id, ver, StringComparison.OrdinalIgnoreCase))
                                     ?? list.Find(v => string.Equals(v.Version, ver, StringComparison.OrdinalIgnoreCase));
                        if (target == null) { Console.Error.WriteLine("未安装基岩版 " + ver); break; }

                        var account = client.Bedrock.Accounts.LoadAccount();
                        if (account != null)
                        {
                            try
                            {
                                var cred = await client.Bedrock.Accounts.EnsureCredentialsAsync(account, false, p, ct)
                                    .ConfigureAwait(false);
                                Console.WriteLine("账号票据已就绪: " + cred.ToText());
                            }
                            catch (Exception ex)
                            {
                                Console.Error.WriteLine("账号票据不可用（游戏可能无法通过版权校验）: " + ex.Message);
                            }
                        }

                        var session = client.Bedrock.Launch(target, new BedrockLaunchSettings { Silent = a.Has("--silent") });
                        var diag = await session.ExitTask.ConfigureAwait(false);
                        Console.WriteLine(diag.ToText());
                        break;
                    }

                case "crash":
                    {
                        Console.WriteLine(client.Bedrock.AnalyzeLastCrash().ToText());
                        break;
                    }

                default:
                    Console.Error.WriteLine("未知子命令: bedrock " + sub);
                    break;
            }
        }

        private static void ProxyCommand(OxygenClient client, ArgSet a)
        {
            var proxy = client.Options.Proxy;
            var detected = ProxySettings.DetectSystemProxy();
            Console.WriteLine("当前代理模式: " + (proxy?.Mode ?? "system"));
            Console.WriteLine("生效情况: " + (proxy?.ToText() ?? "系统代理"));
            Console.WriteLine("系统检测: " + (detected ?? "未检测到系统代理"));
            Console.WriteLine("认证端点: " + client.Endpoints.ToText());
        }

        private static readonly HashSet<string> BoolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--no-assets", "--isolate", "--demo", "--no-config", "--help", "--silent"
        };

        private static ArgSet ParseArgs(string[] args)
        {
            var set = new ArgSet();
            for (int i = 0; i < args.Length; i++)
            {
                var s = args[i];
                if (s.StartsWith("--"))
                {
                    var key = s;
                    string val = null;
                    if (BoolFlags.Contains(key)) val = "true";
                    else if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) val = args[++i];
                    set.Flags[key] = val ?? "true";
                }
                else set.Positionals.Add(s);
            }
            return set;
        }

        private class ArgSet
        {
            public Dictionary<string, string> Flags { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Positionals { get; } = new List<string>();

            public bool Has(string k) => Flags.ContainsKey(k);
            public string Get(string k) => Flags.TryGetValue(k, out var v) ? v : null;
            public int Int(string k, int def) => Flags.TryGetValue(k, out var v) && int.TryParse(v, out var n) ? n : def;
            public int? IntOrNull(string k) => Flags.TryGetValue(k, out var v) && int.TryParse(v, out var n) ? n : (int?)null;
            public string Positional(int i) => i < Positionals.Count ? Positionals[i] : null;
            public string Required(int i, string usage)
            {
                var v = Positional(i);
                if (string.IsNullOrEmpty(v)) throw new ArgumentException("用法: " + usage);
                return v;
            }
        }

        private static void AccountsCommand(OxygenClient client, ArgSet a)
        {
            var sub = (a.Positional(0) ?? "list").ToLowerInvariant();
            switch (sub)
            {
                case "list":
                    {
                        var accounts = client.GetAccounts();
                        if (accounts.Count == 0)
                        {
                            Console.WriteLine("没有已保存的账号。");
                            return;
                        }
                        var active = client.Accounts.ActiveKey;
                        Console.WriteLine("已保存 " + accounts.Count + " 个账号:");
                        foreach (var acc in accounts)
                        {
                            var kind = acc.IsOffline ? "离线" : (acc.IsExternal ? "外置" : "微软");
                            var mark = string.Equals(acc.Name, active, StringComparison.OrdinalIgnoreCase) ? "* " : "  ";
                            Console.WriteLine(mark + acc.Name + "  [" + kind + "]  " + acc.Uuid);
                        }
                        break;
                    }

                case "switch":
                    {
                        var key = a.Required(1, "accounts switch <名字|UUID>");
                        var account = client.SwitchAccount(key);
                        Console.WriteLine(account == null ? "未找到账号: " + key : "已切换到 " + account.Name);
                        break;
                    }

                case "remove":
                    {
                        var key = a.Required(1, "accounts remove <名字|UUID>");
                        Console.WriteLine(client.RemoveAccount(key) ? "已删除账号: " + key : "未找到账号: " + key);
                        break;
                    }

                default:
                    Console.Error.WriteLine("未知子命令: " + sub + "（可用: list / switch / remove）");
                    break;
            }
        }

        private static async Task IntegrityCommandAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var sub = (a.Positional(0) ?? "check").ToLowerInvariant();
            var versionId = a.Positional(1) ?? a.Get("--version");
            if (string.IsNullOrEmpty(versionId))
            {
                Console.Error.WriteLine("用法: integrity check|repair <versionId>");
                return;
            }

            var report = sub == "repair"
                ? await client.RepairIntegrityAsync(versionId, p, ct)
                : await client.CheckIntegrityAsync(versionId, p, ct);
            Console.WriteLine(report.ToText());
            if (!report.Ok && sub != "repair")
                Console.WriteLine("提示: 执行 integrity repair " + versionId + " 可自动重新下载损坏或缺失的文件。");
        }

        private static void BackupCommand(OxygenClient client, ArgSet a, IProgress<string> p)
        {
            var sub = (a.Positional(0) ?? "list").ToLowerInvariant();
            var versionId = a.Get("--version");
            if (string.IsNullOrEmpty(versionId) && (sub == "world" || sub == "game")) versionId = a.Positional(1);
            var gameDir = a.Get("--game-dir") ??
                (string.IsNullOrEmpty(versionId) ? client.Options.MinecraftDirectory : client.Options.GameDir(versionId));

            switch (sub)
            {
                case "world":
                    {
                        if (string.IsNullOrEmpty(versionId)) { Console.Error.WriteLine("用法: backup world <versionId> [--world 世界名]"); return; }
                        var worlds = a.Get("--world")?.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                        var result = client.BackupWorlds(gameDir, versionId, worlds, p);
                        Console.WriteLine(result.ToText());
                        break;
                    }

                case "game":
                    {
                        if (string.IsNullOrEmpty(versionId)) { Console.Error.WriteLine("用法: backup game <versionId> [--settings]"); return; }
                        var result = client.BackupGame(gameDir, versionId, a.Has("--settings"), p);
                        Console.WriteLine(result.ToText());
                        break;
                    }

                case "list":
                    {
                        var list = client.ListBackups(gameDir);
                        if (list.Count == 0)
                        {
                            Console.WriteLine("没有备份（目录: " + client.Backups.RootFor(gameDir) + "）");
                            return;
                        }
                        Console.WriteLine("共 " + list.Count + " 个备份:");
                        foreach (var entry in list) Console.WriteLine("  " + entry.ToText());
                        break;
                    }

                case "restore":
                    {
                        var zip = a.Required(1, "backup restore <备份文件.zip> [--version 版本] [--game-dir 目录]");
                        var isGame = Path.GetFileName(zip).StartsWith("game", StringComparison.OrdinalIgnoreCase);
                        var result = isGame
                            ? client.RestoreGameBackup(zip, gameDir, p)
                            : client.RestoreWorldBackup(zip, gameDir, p);
                        Console.WriteLine(result.ToText());
                        break;
                    }

                case "delete":
                    {
                        var zip = a.Required(1, "backup delete <备份文件.zip>");
                        string reason;
                        Console.WriteLine(client.DeleteBackup(zip, out reason)
                            ? "已删除备份: " + zip
                            : "未能删除: " + (reason ?? "未知原因"));
                        break;
                    }

                default:
                    Console.Error.WriteLine("未知子命令: " + sub + "（可用: world / game / list / restore / delete）");
                    break;
            }
        }

        private static async Task AuthlibCommandAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var info = await client.EnsureAuthlibInjectorAsync(a.Has("--force"), p, ct).ConfigureAwait(false);
            Console.WriteLine(info.ToText());
            var apiRoot = a.Get("--auth-base") ?? client.Options.ExternalAuthBase;
            if (!string.IsNullOrEmpty(apiRoot))
                Console.WriteLine("注入参数: " + AuthlibInjector.BuildJvmArgument(info.JarPath, apiRoot));
            else
                Console.WriteLine("提示: 尚未配置 externalAuthBase，外置登录启动前请先 config set externalAuthBase <url>");
        }

        private static void LaunchLogCommand(OxygenClient client, ArgSet a)
        {
            var sub = (a.Positional(0) ?? "list").ToLowerInvariant();
            var versionId = a.Get("--version");
            var gameDir = a.Get("--game-dir") ??
                (string.IsNullOrEmpty(versionId) ? client.Options.MinecraftDirectory : client.Options.GameDir(versionId));

            switch (sub)
            {
                case "list":
                    {
                        var max = 20;
                        if (a.Positional(1) != null) int.TryParse(a.Positional(1), out max);
                        var list = client.ListLaunchLogs(gameDir, max);
                        if (list.Count == 0) { Console.WriteLine("暂无启动记录（" + Path.Combine(gameDir, "Oxygen", "logs") + "）"); break; }
                        foreach (var r in list)
                        {
                            Console.WriteLine("  " + r.StartedAt.ToString("yyyy-MM-dd HH:mm:ss") + "  " + (r.VersionId ?? "-") +
                                              "  退出码 " + (r.ExitCode.HasValue ? r.ExitCode.Value.ToString() : "-") +
                                              (r.StartFailed ? "（启动失败）" : r.Crashed ? "（崩溃）" : "") +
                                              (string.IsNullOrEmpty(r.DiagnosisTitle) ? "" : "  " + r.DiagnosisTitle));
                        }
                        break;
                    }

                case "show":
                    {
                        var path = a.Required(1, "launch-log show <json路径>");
                        var record = client.ReadLaunchLog(path);
                        if (record == null) { Console.Error.WriteLine("无法读取启动记录: " + path); break; }
                        Console.WriteLine(record.ToText());
                        break;
                    }

                case "prune":
                    {
                        var keep = 50;
                        if (a.Positional(1) != null) int.TryParse(a.Positional(1), out keep);
                        Console.WriteLine("已清理 " + client.PruneLaunchLogs(gameDir, keep) + " 条启动记录");
                        break;
                    }

                default:
                    Console.Error.WriteLine("未知子命令: launch-log " + sub);
                    break;
            }
        }

        private static async Task ServerCommandAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var sub = (a.Positional(0) ?? "list").ToLowerInvariant();
            var versionId = a.Get("--version");
            var gameDir = a.Get("--game-dir") ??
                (string.IsNullOrEmpty(versionId) ? client.Options.MinecraftDirectory : client.Options.GameDir(versionId));

            switch (sub)
            {
                case "list":
                    {
                        var list = client.LoadServers(gameDir);
                        Console.WriteLine("servers.dat: " + list.Path);
                        Console.WriteLine(list.ToText());
                        break;
                    }

                case "add":
                    {
                        var name = a.Required(1, "server add <名称> <地址[:端口]> [--version 版本]");
                        var ip = a.Required(2, "server add <名称> <地址[:端口]>");
                        var list = client.LoadServers(gameDir);
                        list.Add(name, ip, a.Has("--accept-textures"));
                        list.Save();
                        Console.WriteLine("已添加服务器 " + name + " (" + ip + ")");
                        break;
                    }

                case "remove":
                    {
                        var key = a.Required(1, "server remove <名称|地址> [--version 版本]");
                        var list = client.LoadServers(gameDir);
                        Console.WriteLine(list.Remove(key) ? "已删除服务器: " + key : "未找到服务器: " + key);
                        break;
                    }

                case "rename":
                    {
                        var key = a.Required(1, "server rename <名称|地址> <新名称>");
                        var newName = a.Required(2, "server rename <名称|地址> <新名称>");
                        var list = client.LoadServers(gameDir);
                        Console.WriteLine(list.Rename(key, newName) ? "已重命名为 " + newName : "未找到服务器: " + key);
                        break;
                    }

                case "ping":
                    {
                        var list = client.LoadServers(gameDir);
                        if (list.Entries.Count == 0)
                        {
                            Console.WriteLine("服务器列表为空。");
                            return;
                        }
                        var statuses = await client.PingServersAsync(list.Entries.Select(e => e.Ip),
                            a.Int("--protocol", 47), ct);
                        foreach (var status in statuses) Console.WriteLine(status.ToText());
                        break;
                    }

                default:
                    Console.Error.WriteLine("未知子命令: " + sub + "（可用: list / add / remove / rename / ping）");
                    break;
            }
        }

        private static async Task ModUpdateCommandAsync(OxygenClient client, ArgSet a, IProgress<string> p, CancellationToken ct)
        {
            var sub = (a.Positional(0) ?? "check").ToLowerInvariant();
            var instanceId = a.Get("--instance");
            var versionId = a.Get("--version") ?? a.Positional(1);

            string gameDir, loader, gameVersion;
            if (!string.IsNullOrEmpty(instanceId))
            {
                var instance = client.Instances.Get(instanceId);
                if (instance == null) { Console.Error.WriteLine("实例不存在: " + instanceId); return; }
                gameDir = instance.EffectiveModsDir(client.Options);
                loader = instance.Config.Loader;
                gameVersion = instance.Config.VersionId;
            }
            else
            {
                if (string.IsNullOrEmpty(versionId))
                {
                    Console.Error.WriteLine("用法: mod-update check|install-deps <versionId> [--loader fabric]  或  --instance <id>");
                    return;
                }
                gameDir = Path.Combine(client.Options.GameDir(versionId), "mods");
                loader = a.Get("--loader") ?? "fabric";
                gameVersion = versionId;
            }

            switch (sub)
            {
                case "check":
                    {
                        var report = await client.CheckModUpdatesAsync(gameDir, loader, gameVersion, p, ct);
                        Console.WriteLine(report.ToText());
                        break;
                    }

                case "install-deps":
                    {
                        var result = await client.InstallMissingModDependenciesAsync(gameDir, loader, gameVersion, p, ct);
                        Console.WriteLine(result.ToText());
                        break;
                    }

                default:
                    Console.Error.WriteLine("未知子命令: " + sub + "（可用: check / install-deps）");
                    break;
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("Oxygen 启动器 CLI  (.NET Framework 4.8)");
            Console.WriteLine();
            Console.WriteLine("用法: Oxygen.Cli <命令> [参数] [选项]");
            Console.WriteLine();
            Console.WriteLine("命令:");
            Console.WriteLine("  list-versions [type]                 列出版本 (release/snapshot)");
            Console.WriteLine("  install <mcVersion>                  下载并安装原版 (--no-assets 跳过资源)");
            Console.WriteLine("  launch <versionId>                   启动游戏（自动安装缺失内容）");
            Console.WriteLine("      --ram <mb>  最大内存（缺省 0 = 自动按机器/模组计算）");
            Console.WriteLine("      --xms <mb>  最小内存（缺省 0 = 自动）");
            Console.WriteLine("      --json      退出后输出完整诊断 JSON");
            Console.WriteLine("  memory [versionId]                   显示自动内存建议 (-Xms/-Xmx)");
            Console.WriteLine("  crash <versionId>                    诊断上次崩溃 (--log 指定日志文件)");
            Console.WriteLine("  login                                微软设备码登录（浏览器授权，无需密码输入到本程序）");
            Console.WriteLine("      --offline <名字>                 离线登录（UUID 由名字派生）");
            Console.WriteLine("      --silent                         用已保存的 refresh_token 静默登录");
            Console.WriteLine("      --remote                         第二种方式：远程连接登录 (aka.ms/remoteconnect)");
            Console.WriteLine("      --code <地址或授权码>            配合 --remote 免交互回填");
            Console.WriteLine("      --no-browser                     配合 --remote 不自动拉起浏览器");
            Console.WriteLine("      --external <用户名> --password <密码> [--auth-base <url>]   外置登录（LittleSkin 等 Yggdrasil）");
            Console.WriteLine("  logout                               登出并删除本地保存的账号凭据");
            Console.WriteLine("  whoami                               显示当前账号 (--json 输出结构化字段)");
            Console.WriteLine("  loaders <mcVersion>                  查询 fabric/quilt 可用加载器版本");
            Console.WriteLine("  install-loader <loader> <mc> [ver]   安装加载器 (fabric/quilt/forge/neoforge/optifine)");
            Console.WriteLine("  modrinth search <query>              搜索模组/光影/材质/整合包 (--type mod|shader|resourcepack|modpack|datapack)");
            Console.WriteLine("      --loader fabric,forge,neoforge,quilt,iris,optifine   按加载器筛选（逗号分隔）");
            Console.WriteLine("      --game 1.20.1,1.21      按游戏版本筛选    --sort relevance|downloads|follows|newest|updated");
            Console.WriteLine("      --limit N --offset N --json");
            Console.WriteLine("  modrinth info <slug|id>              查看详情：简介/支持版本/加载器/图片/发布日期");
            Console.WriteLine("  modrinth versions <slug|id>          列出全部版本（版本范围、加载器、发布日期）");
            Console.WriteLine("  modrinth install <slug|id>           下载并安装 (--loader --game --version)");
            Console.WriteLine("  curseforge search <query>            搜索（API Key 取自环境变量 CURSEFORGE_API_KEY）");
            Console.WriteLine("  curseforge install <modId> <fileId>  下载（同上，Key 取自环境变量）");
            Console.WriteLine("  modpack <file.mrpack|zip>            解包安装整合包 (--instance <dir>)");
            Console.WriteLine("  download <url> <dest>                下载任意文件");
            Console.WriteLine("  instance list|create|delete|rename|duplicate|export|export-mrpack|import|info|set|launch|trash");
            Console.WriteLine("      instance create <名称> <版本> [--loader fabric] [--loader-version x]");
            Console.WriteLine("      instance delete <id> [--permanent]         默认移入回收站（--permanent 直接永久删除）");
            Console.WriteLine("      instance rename <id> <新名称>              重命名实例");
            Console.WriteLine("      instance export <id> [zip路径]             导出实例（instance.json/mods/config/saves）");
            Console.WriteLine("      instance export-mrpack <id> [输出路径]      导出为 Modrinth 整合包 .mrpack（可直接分享）");
            Console.WriteLine("      instance import <zip路径> [新名称]          从 zip 导入实例（绝不覆盖已有实例）");
            Console.WriteLine("      instance trash list|restore|empty|purge     回收站：列出 / 还原 / 清空 / 按天数清理");
            Console.WriteLine("      instance trash restore <名称> [新名称]      从回收站还原为实例");
            Console.WriteLine("      instance trash purge <天数>                 清理超过 N 天的回收站条目");
            Console.WriteLine("      instance set <id> java <java路径>          实例专属 Java");
            Console.WriteLine("      instance set <id> jvmargs <参数>           实例专属 JVM 参数");
            Console.WriteLine("      instance set <id> env KEY=VALUE            实例专属环境变量");
            Console.WriteLine("      instance launch <id>                       按实例配置启动");
            Console.WriteLine("  mod list|enable|disable|enable-all|disable-all <实例id|mods目录> [文件名]");
            Console.WriteLine("      mod list <实例id>                          列出 Mod 与启用状态（.jar ↔ .jar.disabled）");
            Console.WriteLine("      mod disable <实例id> <文件名>              禁用单个 Mod（改名 .jar.disabled）");
            Console.WriteLine("      mod disable-all <实例id>                   禁用全部 Mod");
            Console.WriteLine("  preflight <实例id | 游戏目录>        启动前 Mod 预校验（缺失前置 / ID 冲突）");
            Console.WriteLine("  integrity check|repair <versionId>   校验 libraries/assets/客户端 jar 的 SHA1（repair 自动重下）");
            Console.WriteLine("  backup world|game|list|restore|delete");
            Console.WriteLine("      backup world <版本> [--world 世界名]     备份存档到 Oxygen/backup/world/<版本>/saves.zip");
            Console.WriteLine("      backup game <版本> [--settings]        备份整个游戏目录（可选含版本设置）");
            Console.WriteLine("      backup list                            列出全部备份（--version 指定游戏目录）");
            Console.WriteLine("      backup restore <备份.zip>              恢复（已存在时自动用 (原名).backup{N}，绝不覆盖）");
            Console.WriteLine("      backup delete <备份.zip>               删除备份");
            Console.WriteLine("  server list|add|remove|rename|ping      servers.dat 服务器列表（--version 指定游戏目录）");
            Console.WriteLine("      server add <名称> <地址[:端口]>         添加服务器    server ping  一次性查看多个服务器状态");
            Console.WriteLine("  mod-update check|install-deps          模组更新检查（仅提示）/ 缺失前置自动下载");
            Console.WriteLine("      --instance <id>  按实例的加载器与版本查询；或 <versionId> --loader fabric");
            Console.WriteLine("  accounts list|switch|remove             多账号列表 / 切换 / 删除");
            Console.WriteLine("  java-download <主版本>               自动下载官方 Java 运行时到 runtime/");
            Console.WriteLine("  bedrock list|install|import-store|detect|detect-packages|manifest-refresh|installed");
            Console.WriteLine("  bedrock install-package|install-url|import-instance|deploy-loader|login|login-device|account|accounts|logout|launch|crash");
            Console.WriteLine("      bedrock accounts list|switch|remove|clear  基岩版多账号：列出 / 切换 / 删除 / 全部清除");
            Console.WriteLine("      bedrock servers list|add|remove|rename|ping  基岩版服务器列表（servers.json）");
            Console.WriteLine("      bedrock servers add <地址[:端口]> [名称]     添加并保存服务器");
            Console.WriteLine("      bedrock servers ping                       批量 ping 已保存的服务器（人数/延迟/版本）");
            Console.WriteLine("      bedrock install <版本号>           从清单下载隔离版");
            Console.WriteLine("      bedrock install-package <文件> [版本]  从本地 .msix/.appx/.msixbundle/.zip 安装（无需商店）");
            Console.WriteLine("      bedrock install-url <直链> [版本]      从安装包直链安装（无需商店）");
            Console.WriteLine("      bedrock detect                     扫描本机已安装的商店版（UWP/GDK）");
            Console.WriteLine("      bedrock detect-packages            列出 Microsoft.Minecraft* Appx 包及包形态");
            Console.WriteLine("      bedrock manifest-refresh           刷新版本清单（核心远程清单 → 本地缓存 → 核心内置清单）");
            Console.WriteLine("      bedrock import-store <目录> [版本] 导入商店版（只登记路径）");
            Console.WriteLine("      bedrock import-instance <文件> <实例名> [版本]  解包到独立实例目录（隔离便携版）");
            Console.WriteLine("      bedrock deploy-loader <版本|实例> [--loader levi|bloader] [--loader-version x]");
            Console.WriteLine("      --lip-url <地址> --bloader-url <地址>   覆盖核心内置的加载器地址（可选）；--no-network 强制离线");
            Console.WriteLine("      bedrock login --msa-token <令牌>    用微软访问令牌换基岩版票据");
            Console.WriteLine("      bedrock login-device               设备码登录（内置流程，client_id 取自配置）");
            Console.WriteLine("      bedrock account                    检查已保存账号与票据是否有效");
            Console.WriteLine("      bedrock logout                     清除基岩版账号与票据缓存");
            Console.WriteLine("      bedrock launch <版本号> [--silent] 启动基岩版（启动前自动刷新票据）并解析崩溃日志");
            Console.WriteLine("      bedrock ping <地址[:端口]> [更多...]  RakNet ping 基岩版服务器（在线人数/延迟/版本）");
            Console.WriteLine("  authlib [--force]                    下载/更新 authlib-injector（外置登录自动注入）");
            Console.WriteLine("  launch-log list|show|prune           启动记录 launch-*.json（--version 指定游戏目录）");
            Console.WriteLine("      launch-log list [数量]             列出最近的启动记录");
            Console.WriteLine("      launch-log show <json路径>         查看单次启动记录");
            Console.WriteLine("      launch-log prune [保留条数]        清理最早的启动记录");
            Console.WriteLine("  proxy                                显示当前代理与认证中转状态");
            Console.WriteLine("  java [mcVersion]                     列出本机 Java 并显示自动选择结果");
            Console.WriteLine("  config show|path|get|set|reset       读写 <mc>/Oxygen/config.json");
            Console.WriteLine("      config set downloadSource official         改用 Mojang 官方源（海外）");
            Console.WriteLine("      config set versionIsolation true           开启版本隔离");
            Console.WriteLine("      config set javaPath <java路径>             全局指定 Java");
            Console.WriteLine("      config set javaByVersion <版本id> <路径>   按版本指定 Java");
            Console.WriteLine("      config set javaMajor 17                    强制使用某个 Java 主版本");
            Console.WriteLine("      config set curseForgeApiKey <key>          填写 CurseForge Key（不硬编码）");
            Console.WriteLine("      config set authClientId <client_id>        微软登录用 Azure 应用 client_id（公开标识，非密钥）");
            Console.WriteLine("      config set externalAuthBase <url>          外置登录地址，如 https://littleskin.cn/api/yggdrasil");
            Console.WriteLine("      config set authlibInjectorUrl <url>       自定义 authlib-injector 元数据地址（默认官方 latest.json）");
            Console.WriteLine("      config set skipModUpdatePrompt true        启动前不再提示模组更新");
            Console.WriteLine("      config set customMirror <前缀>=<替换>      自定义下载源（配合 downloadSource custom）");
            Console.WriteLine("      config set maxMemoryMb 8192                固定最大内存（不设则自动计算）");
            Console.WriteLine("      config set minMemoryMb 1024                固定最小内存");
            Console.WriteLine("      config reset                               恢复全部默认配置");
            Console.WriteLine();
            Console.WriteLine("常用选项:");
            Console.WriteLine("  --dir <path>   .minecraft 目录");
            Console.WriteLine("  --mirror <n>   bmclapi|official（默认取配置文件，缺省 bmclapi）");
            Console.WriteLine("  --java <path>  java.exe/javaw.exe");
            Console.WriteLine("  --threads <n>  单文件并发连接数（HTTP Range 分块，默认取配置/4）");
            Console.WriteLine("  --parallel <n> 同时下载的文件数（默认取配置/6）");
            Console.WriteLine("  --isolate      本次启动启用版本隔离");
            Console.WriteLine("  --no-config    忽略 <mc>/Oxygen/config.json");
            Console.WriteLine("  --player <n>   --uuid <u>  --ram <mb>  --width <w> --height <h>");
            Console.WriteLine("  --account      启动时使用已保存账号（静默登录后自动填充 uuid/token）");
            Console.WriteLine("  --client-id <id>  本次运行使用的 Azure 应用 client_id（覆盖配置文件）");
            Console.WriteLine("  --proxy <url|system|none>  网络代理（custom 时填 http://127.0.0.1:7890）");
            Console.WriteLine("  --relay <base> --relay-mode path|query  认证接口中转地址");
            Console.WriteLine("  CurseForge API Key：配置文件 curseForgeApiKey 或环境变量 CURSEFORGE_API_KEY（不硬编码）");
        }
    }
}