using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Oxygen;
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

                case "download":
                    await DownloadAsync(client, parsed, progress, ct);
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

        private static readonly HashSet<string> BoolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--no-assets", "--isolate", "--demo", "--no-config", "--help"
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
            Console.WriteLine("  java [mcVersion]                     列出本机 Java 并显示自动选择结果");
            Console.WriteLine("  config show|path|get|set|reset       读写 <mc>/Oxygen/config.json");
            Console.WriteLine("      config set downloadSource official         改用 Mojang 官方源（海外）");
            Console.WriteLine("      config set versionIsolation true           开启版本隔离");
            Console.WriteLine("      config set javaPath <java路径>             全局指定 Java");
            Console.WriteLine("      config set javaByVersion <版本id> <路径>   按版本指定 Java");
            Console.WriteLine("      config set javaMajor 17                    强制使用某个 Java 主版本");
            Console.WriteLine("      config set curseForgeApiKey <key>          填写 CurseForge Key（不硬编码）");
            Console.WriteLine("      config set authClientId <client_id>        微软登录用 Azure 应用 client_id（公开标识，非密钥）");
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
            Console.WriteLine("  CurseForge API Key：配置文件 curseForgeApiKey 或环境变量 CURSEFORGE_API_KEY（不硬编码）");
        }
    }
}