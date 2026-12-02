using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Oxygen
{
    /// <summary>崩溃分析上下文：退出码、Java 情况、日志路径等。</summary>
    public class CrashContext
    {
        public string VersionId { get; set; }
        public string GameDir { get; set; }
        public int ExitCode { get; set; }
        public bool StartFailed { get; set; }
        public string LogPath { get; set; }
        public int RequiredJava { get; set; }
        public int ActualJava { get; set; }
        public int MaxMemoryMb { get; set; }
        public List<string> ModFiles { get; set; } = new List<string>();
    }

    /// <summary>
    /// 崩溃分析器：把游戏输出与日志转换为「原因 + 解决方案」。
    /// 命中已知特征时给出精确结论；完全未命中时明确输出「未知原因导致崩溃」，
    /// 且始终要求用户提供游戏运行日志（而不是截图）。
    /// </summary>
    public static class CrashAnalyzer
    {
        private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.Compiled;

        private class Rule
        {
            public string Id;
            public string Category;
            public string Title;
            public Regex[] Patterns;
            public string[] Solutions;
            public Func<List<string>, CrashContext, string> Cause;
            public Func<CrashContext, bool> Guard;
            public string Confidence = "high";
        }

        private static readonly List<Rule> Rules = BuildRules();

        public static DiagnosisResult AnalyzeExit(int exitCode, IEnumerable<string> lines, CrashContext ctx)
        {
            var list = lines == null ? new List<string>() : lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            ctx = ctx ?? new CrashContext();
            ctx.ExitCode = exitCode;

            if (exitCode == 0 && !HasCrashMarkers(list))
            {
                return new DiagnosisResult
                {
                    RuleId = "normal",
                    Category = "normal",
                    Title = "游戏已正常退出",
                    Cause = "游戏进程退出码为 0，未检测到崩溃特征。",
                    Solutions = new List<string>(),
                    Confidence = "high",
                    Matched = true,
                    LogPath = ctx.LogPath
                };
            }

            return Analyze(list, ctx);
        }

        public static DiagnosisResult Analyze(IEnumerable<string> lines, CrashContext ctx)
        {
            var list = lines == null ? new List<string>() : lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            ctx = ctx ?? new CrashContext();

            foreach (var rule in Rules)
            {
                if (rule.Guard != null && !rule.Guard(ctx)) continue;
                var hits = CollectHits(list, rule);
                if (hits.Count == 0) continue;

                return new DiagnosisResult
                {
                    RuleId = rule.Id,
                    Category = rule.Category,
                    Title = rule.Title,
                    Cause = rule.Cause != null ? rule.Cause(hits, ctx) : rule.Title,
                    Solutions = new List<string>(rule.Solutions ?? new string[0]),
                    Evidence = hits,
                    Confidence = rule.Confidence,
                    Matched = true,
                    LogPath = ctx.LogPath
                };
            }

            var javaHint = JavaMismatchHint(ctx);
            if (!string.IsNullOrEmpty(javaHint))
            {
                return new DiagnosisResult
                {
                    RuleId = "java_mismatch_context",
                    Category = "java_mismatch",
                    Title = "Java 版本与游戏版本不匹配",
                    Cause = javaHint,
                    Solutions = new List<string>
                    {
                        "安装与游戏版本匹配的 Java（旧版 1.16.5 及更早用 Java 8，1.17-1.20.4 用 Java 17，1.20.5+ 用 Java 21）。",
                        "在 Oxygen/config.json 中设置 javaPath，或用 javaByVersion 为当前版本单独指定 Java。",
                        "确认没有使用 32 位 Java。"
                    },
                    Confidence = "medium",
                    Matched = true,
                    LogPath = ctx.LogPath
                };
            }

            return BuildUnknown(ctx, list);
        }

        public static DiagnosisResult AnalyzeStartFailure(Exception ex, CrashContext ctx)
        {
            ctx = ctx ?? new CrashContext();
            ctx.StartFailed = true;
            var msg = ex?.Message ?? "";

            if (ex is System.ComponentModel.Win32Exception)
            {
                return new DiagnosisResult
                {
                    RuleId = "java_not_found",
                    Category = "java_mismatch",
                    Title = "无法启动 Java 进程",
                    Cause = "启动器找不到可执行的 Java：" + msg,
                    Solutions = new List<string>
                    {
                        "安装 Java，并在 Oxygen/config.json 中设置 javaPath 指向 java.exe / javaw.exe。",
                        "如果 Java 安装在非标准目录，使用 javaByVersion 按版本指定。",
                        "确认路径中没有中文或特殊字符，且文件未被杀毒软件隔离。"
                    },
                    Confidence = "high",
                    Matched = true,
                    LogPath = ctx.LogPath
                };
            }

            return new DiagnosisResult
            {
                RuleId = "start_failed",
                Category = "launch_failed",
                Title = "游戏启动失败",
                Cause = "启动进程时发生异常：" + msg,
                Solutions = new List<string>
                {
                    "检查 Oxygen/config.json 中的 javaPath 是否正确。",
                    "确认游戏文件完整（可在启动器中选择重新校验/重装）。",
                    "将下方日志发送给开发者（不要只发截图）。"
                },
                Confidence = "medium",
                Matched = true,
                LogPath = ctx.LogPath
            };
        }

        public static bool HasCrashMarkers(IEnumerable<string> lines)
        {
            foreach (var l in lines ?? Enumerable.Empty<string>())
            {
                if (l.IndexOf("Exception in thread", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (l.IndexOf("crash-report", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (l.IndexOf("A fatal error has been detected", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (l.IndexOf("Unhandled exception", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (l.IndexOf("java.lang.Error", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (l.IndexOf("[FATAL]", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static DiagnosisResult BuildUnknown(CrashContext ctx, List<string> lines)
        {
            var cause = "日志中没有匹配到已知的崩溃特征，无法自动定位原因。";
            if (ctx.StartFailed) cause = "游戏进程未能正常启动。";
            else if (ctx.ExitCode != 0) cause += "（进程退出码 " + ctx.ExitCode + "）";

            var evidence = lines
                .Where(l => l.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            l.IndexOf("exception", StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(l => l.Trim())
                .Distinct()
                .Take(5)
                .ToList();

            return new DiagnosisResult
            {
                RuleId = "unknown",
                Category = "unknown",
                Title = "未知原因导致崩溃",
                Cause = cause,
                Solutions = new List<string>
                {
                    "把 Oxygen 生成的游戏运行日志（不是窗口截图）发送给开发者，日志中包含完整堆栈信息。",
                    "临时移除最近新增的模组/光影/资源包后重试，逐步定位问题来源。",
                    "确认 Java 版本、加载器版本与游戏版本匹配。",
                    "尝试删除 config 目录下的选项文件或使用启动器修复功能重建游戏文件。"
                },
                Evidence = evidence,
                Confidence = "low",
                Matched = false,
                LogPath = ctx.LogPath
            };
        }

        private static string JavaMismatchHint(CrashContext ctx)
        {
            if (ctx == null || ctx.RequiredJava <= 0 || ctx.ActualJava <= 0) return null;
            if (ctx.RequiredJava == ctx.ActualJava) return null;
            if (ctx.RequiredJava <= 8 && ctx.ActualJava >= 9)
                return "该版本需要 Java 8，但当前使用的是 Java " + ctx.ActualJava +
                       "。旧版游戏（1.16.5 及更早）在 Java 9+ 上通常会直接崩溃。";
            if (ctx.ActualJava < ctx.RequiredJava)
                return "该版本需要 Java " + ctx.RequiredJava + "，但当前使用的 Java " + ctx.ActualJava + " 过低。";
            return null;
        }

        private static List<string> CollectHits(List<string> lines, Rule rule)
        {
            var hits = new List<string>();
            foreach (var line in lines)
            {
                var text = line.Trim();
                foreach (var rx in rule.Patterns)
                {
                    if (!rx.IsMatch(text)) continue;
                    if (!hits.Contains(text)) hits.Add(text.Length > 500 ? text.Substring(0, 500) : text);
                    break;
                }
                if (hits.Count >= 5) break;
            }
            return hits;
        }

        private static string JoinHits(List<string> hits)
        {
            var joined = string.Join("\n", hits);
            return joined.Length > 600 ? joined.Substring(0, 600) + "..." : joined;
        }

        private static string ModIdsFrom(List<string> hits)
        {
            var ids = new List<string>();
            foreach (var h in hits)
            {
                foreach (Match m in Regex.Matches(h, @"Mod ID:?\s*['""]?([A-Za-z0-9_\-\.]+)['""]?", RegexOptions.IgnoreCase))
                    if (!ids.Contains(m.Groups[1].Value)) ids.Add(m.Groups[1].Value);
                foreach (Match m in Regex.Matches(h, @"(?:requires|缺少|需要)\s+['""]?([A-Za-z0-9_\-\.]{3,})['""]?", RegexOptions.IgnoreCase))
                    if (!ids.Contains(m.Groups[1].Value)) ids.Add(m.Groups[1].Value);
            }
            return ids.Count == 0 ? null : string.Join("、", ids.Take(6));
        }

        private static int JavaMajorFromClassVersion(int classVersion)
        {
            return classVersion - 44;
        }

        private static string ClassVersionHint(List<string> hits, CrashContext ctx)
        {
            var joined = JoinHits(hits);
            var need = 0;
            var m = Regex.Match(joined, @"class file version (\d+)", RegexOptions.IgnoreCase);
            if (m.Success) need = JavaMajorFromClassVersion(int.Parse(m.Groups[1].Value));
            if (need <= 0)
            {
                m = Regex.Match(joined, @"Unsupported class file major version (\d+)", RegexOptions.IgnoreCase);
                if (m.Success) need = JavaMajorFromClassVersion(int.Parse(m.Groups[1].Value));
            }
            if (need <= 0 && ctx != null && ctx.RequiredJava > 0) need = ctx.RequiredJava;

            var actual = ctx?.ActualJava ?? 0;
            var text = need > 0
                ? "游戏或模组使用了 Java " + need + " 编译，当前 Java 版本过低。"
                : "游戏或模组与当前 Java 版本不兼容。";
            if (actual > 0) text += "（当前 Java " + actual + "，需要 Java " + (need > 0 ? need.ToString() : "更高版本") + "）";
            return text;
        }

        private static List<Rule> BuildRules()
        {
            var rules = new List<Rule>();

            rules.Add(new Rule
            {
                Id = "java_unsupported_class",
                Category = "java_mismatch",
                Title = "Java 版本过低（类文件版本不兼容）",
                Patterns = new[]
                {
                    new Regex(@"Unsupported class file major version", Opt),
                    new Regex(@"has been compiled by a more recent version of the Java Runtime", Opt),
                    new Regex(@"UnsupportedClassVersionError", Opt),
                    new Regex(@"only recognizes class file versions up to", Opt),
                    new Regex(@"class file version \d+\.0", Opt)
                },
                Cause = ClassVersionHint,
                Solutions = new[]
                {
                    "安装更高版本的 Java（1.17-1.20.4 需要 Java 17，1.20.5+ 需要 Java 21）。",
                    "在 Oxygen/config.json 设置 javaPath，或用 javaByVersion 为当前版本指定 Java。",
                    "若使用旧版游戏（1.16.5 及更早），请改装 Java 8。"
                }
            });

            rules.Add(new Rule
            {
                Id = "java_legacy_on_new",
                Category = "java_mismatch",
                Title = "旧版游戏不兼容高版本 Java",
                Patterns = new[]
                {
                    new Regex(@"InaccessibleObjectException", Opt),
                    new Regex(@"sun\.misc\.(Unsafe|BASE64Decoder)", Opt),
                    new Regex(@"NoClassDefFoundError: javax/xml/bind", Opt),
                    new Regex(@"NoClassDefFoundError: java/rmi", Opt),
                    new Regex(@"IllegalArgumentException: Unsupported", Opt)
                },
                Guard = c => c == null || c.RequiredJava <= 8 || c.RequiredJava == 0,
                Cause = (hits, ctx) => "旧版游戏/Forge 在 Java 9+ 上缺少内部 API 支持，通常会直接崩溃。" +
                                        (ctx != null && ctx.ActualJava > 0 ? "（当前 Java " + ctx.ActualJava + "）" : ""),
                Solutions = new[]
                {
                    "为旧版游戏安装 Java 8，并在 Oxygen/config.json 中设置 javaPath。",
                    "使用 javaByVersion 只给旧版本指定 Java 8，其他版本仍用新 Java。",
                    "不要使用 Java 11/17/21 启动 1.12.2 及更早的 Forge 整合包。"
                }
            });

            rules.Add(new Rule
            {
                Id = "out_of_memory",
                Category = "out_of_memory",
                Title = "内存不足（堆内存溢出）",
                Patterns = new[]
                {
                    new Regex(@"java\.lang\.OutOfMemoryError", Opt),
                    new Regex(@"Java heap space", Opt),
                    new Regex(@"GC overhead limit exceeded", Opt),
                    new Regex(@"Metaspace", Opt),
                    new Regex(@"Could not reserve enough space for", Opt),
                    new Regex(@"Failed to allocate \d+ bytes", Opt)
                },
                Cause = (hits, ctx) =>
                {
                    var text = "游戏运行时堆内存不足。";
                    if (ctx != null && ctx.MaxMemoryMb > 0) text += "当前上限 -Xmx" + ctx.MaxMemoryMb + "M。";
                    return text + "常见于大型整合包、视距过高或同时加载过多模组。";
                },
                Solutions = new[]
                {
                    "提高 Oxygen/config.json 中的 maxMemoryMb（例如 4096 或 6144），或关闭自动内存后手动指定。",
                    "确认使用 64 位 Java；32 位 Java 无法分配超过约 1 GB 的堆内存。",
                    "降低游戏内视距/渲染距离，关闭其他占用内存的程序。",
                    "减少同时安装的模组数量，或使用优化类模组。"
                }
            });

            rules.Add(new Rule
            {
                Id = "mod_conflict_duplicate",
                Category = "mod_conflict",
                Title = "模组冲突：存在重复模组",
                Patterns = new[]
                {
                    new Regex(@"Duplicate mods found", Opt),
                    new Regex(@"DuplicateModsFoundException", Opt),
                    new Regex(@"duplicate mod id", Opt),
                    new Regex(@"Found duplicate mod", Opt),
                    new Regex(@"two mods with the same id", Opt),
                    new Regex(@"mod id collision", Opt),
                    new Regex(@"is already registered", Opt)
                },
                Cause = (hits, ctx) =>
                {
                    var ids = ModIdsFrom(hits);
                    return "检测到重复注册的模组" + (ids != null ? "：" + ids : "") + "。通常是同一模组放了多个版本，或多个模组使用了相同 mod id。";
                },
                Solutions = new[]
                {
                    "打开 mods 目录，删除同一模组的旧版本，只保留一个与游戏版本匹配的版本。",
                    "检查是否同时安装了功能重复的模组（如两个优化模组、两个同一作者的分支版本）。",
                    "删除后重启游戏；若仍冲突，可按「二分法」逐批启用模组定位。"
                }
            });

            rules.Add(new Rule
            {
                Id = "mod_conflict_mixin",
                Category = "mod_conflict",
                Title = "模组冲突：Mixin 注入失败",
                Patterns = new[]
                {
                    new Regex(@"Mixin apply failed", Opt),
                    new Regex(@"MixinApplyError", Opt),
                    new Regex(@"MixinTransformerError", Opt),
                    new Regex(@"Critical injection failure", Opt),
                    new Regex(@"InvalidInjectionException", Opt),
                    new Regex(@"InvalidMixinException", Opt),
                    new Regex(@"Mixin target", Opt),
                    new Regex(@"mixin\.injection\.", Opt)
                },
                Cause = (hits, ctx) =>
                {
                    var ids = ModIdsFrom(hits);
                    return "多个模组试图修改同一段游戏代码，Mixin 注入冲突" + (ids != null ? "（涉及 " + ids + "）" : "") +
                           "。常见于同时安装多个优化/修改类模组。";
                },
                Solutions = new[]
                {
                    "优先移除功能重叠的模组（例如同时安装多个性能优化模组）。",
                    "把相关模组更新到与当前游戏版本、加载器版本完全匹配的版本。",
                    "使用二分法排查：先禁用一半模组，逐步缩小范围找到冲突的两个模组。"
                }
            });

            rules.Add(new Rule
            {
                Id = "missing_library",
                Category = "missing_library",
                Title = "游戏库文件缺失或损坏",
                Patterns = new[]
                {
                    new Regex(@"NoClassDefFoundError: (org/lwjgl|net/minecraft|com/mojang|java/|javax/|org/apache/)", Opt),
                    new Regex(@"ClassNotFoundException: (org/lwjgl|net/minecraft|com/mojang|org/apache/)", Opt),
                    new Regex(@"UnsatisfiedLinkError", Opt),
                    new Regex(@"no lwjgl in java\.library\.path", Opt),
                    new Regex(@"Failed to locate library", Opt),
                    new Regex(@"Could not initialize class", Opt)
                },
                Cause = (hits, ctx) => "游戏运行库（libraries）缺失或损坏，或 natives 未正确解压：" + JoinHits(hits),
                Solutions = new[]
                {
                    "在启动器中重新安装/修复该版本，让 libraries 与 assets 重新下载。",
                    "删除 libraries 目录后重新下载（文件可能下载不完整）。",
                    "确认没有把 .minecraft 目录放在只读位置，且杀毒软件未隔离 dll。"
                }
            });

            rules.Add(new Rule
            {
                Id = "mod_version_mismatch",
                Category = "mod_incompatible",
                Title = "模组与游戏/加载器版本不匹配",
                Patterns = new[]
                {
                    new Regex(@"NoSuchMethodError", Opt),
                    new Regex(@"NoSuchFieldError", Opt),
                    new Regex(@"AbstractMethodError", Opt),
                    new Regex(@"IllegalAccessError", Opt),
                    new Regex(@"IncompatibleClassChangeError", Opt),
                    new Regex(@"NoClassDefFoundError: (?!org/lwjgl|net/minecraft|com/mojang|java/|javax/|org/apache/)", Opt)
                },
                Cause = (hits, ctx) => "模组调用了当前版本不存在的类/方法，通常说明模组与游戏版本或加载器版本不匹配：" + JoinHits(hits),
                Solutions = new[]
                {
                    "确认每个模组支持当前 Minecraft 版本与加载器版本（Forge/NeoForge/Fabric 版本号）。",
                    "把报错的模组更新或降级到匹配版本；混用不同游戏版本的模组会直接崩溃。",
                    "Forge 整合包不要混入 Fabric 模组，反之亦然。"
                }
            });

            rules.Add(new Rule
            {
                Id = "missing_dependency",
                Category = "missing_dependency",
                Title = "缺少前置模组",
                Patterns = new[]
                {
                    new Regex(@"Missing or unsupported mandatory dependencies", Opt),
                    new Regex(@"Missing required dependency", Opt),
                    new Regex(@"requires any version of", Opt),
                    new Regex(@"which is missing", Opt),
                    new Regex(@"Dependency .* is missing", Opt),
                    new Regex(@"Missing dependency", Opt),
                    new Regex(@"No mods found matching", Opt),
                    new Regex(@"Cannot find required", Opt)
                },
                Cause = (hits, ctx) =>
                {
                    var ids = ModIdsFrom(hits);
                    return "某个模组缺少必需的前置" + (ids != null ? "：" + ids : "") + "，加载器拒绝启动。";
                },
                Solutions = new[]
                {
                    "根据日志中的 Mod ID 安装对应前置模组（如 Fabric API、Forge 的前置库等）。",
                    "确认前置模组的游戏版本与加载器版本与本体一致。",
                    "整合包请使用整合包自带的 mods 目录，不要手动删除其中的前置模组。"
                }
            });

            rules.Add(new Rule
            {
                Id = "mod_loader_mismatch",
                Category = "mod_loader_mismatch",
                Title = "模组加载器不匹配",
                Patterns = new[]
                {
                    new Regex(@"This mod requires (Forge|Fabric|NeoForge|Quilt)", Opt),
                    new Regex(@"Unsupported mod loader", Opt),
                    new Regex(@"requires (Forge|Fabric|NeoForge|Quilt) (loader )?version", Opt),
                    new Regex(@"Mod file .* needs", Opt),
                    new Regex(@"mods\.toml", Opt),
                    new Regex(@"fabric\.mod\.json", Opt)
                },
                Cause = (hits, ctx) => "模组要求的加载器与当前启动的加载器不一致：" + JoinHits(hits),
                Solutions = new[]
                {
                    "Forge 模组只能装在 Forge 版本，Fabric 模组只能装在 Fabric 版本，不能混用。",
                    "使用启动器安装对应加载器后再放入模组。",
                    "NeoForge 与 Forge 模组也不通用，请确认模组支持的加载器。"
                }
            });

            rules.Add(new Rule
            {
                Id = "mc_version_mismatch",
                Category = "mod_incompatible",
                Title = "模组与游戏版本不匹配",
                Patterns = new[]
                {
                    new Regex(@"was designed for Minecraft", Opt),
                    new Regex(@"requires Minecraft", Opt),
                    new Regex(@"Incompatible mod set", Opt),
                    new Regex(@"ModLoadingException", Opt),
                    new Regex(@"is not compatible with", Opt),
                    new Regex(@"only works on Minecraft", Opt)
                },
                Cause = (hits, ctx) => "模组声明支持的游戏版本与当前版本不同：" + JoinHits(hits),
                Solutions = new[]
                {
                    "下载与当前 Minecraft 版本对应的模组文件。",
                    "升级/降级游戏版本以匹配整合包要求的版本。",
                    "确认加载器版本与游戏版本匹配（例如 Forge 47.x 对应 1.20.1）。"
                }
            });

            rules.Add(new Rule
            {
                Id = "corrupt_jar",
                Category = "corrupt_file",
                Title = "游戏文件或模组文件损坏",
                Patterns = new[]
                {
                    new Regex(@"ZipException", Opt),
                    new Regex(@"invalid LOC header", Opt),
                    new Regex(@"Invalid or corrupt jarfile", Opt),
                    new Regex(@"CRC32", Opt),
                    new Regex(@"Bad signature", Opt),
                    new Regex(@"Could not find or load main class", Opt),
                    new Regex(@"error reading", Opt)
                },
                Cause = (hits, ctx) => "jar 文件损坏或下载不完整：" + JoinHits(hits),
                Solutions = new[]
                {
                    "重新下载/重装该版本的游戏本体。",
                    "删除 mods 中最近添加的模组后重新下载（下载中断会损坏 jar）。",
                    "检查磁盘是否有错误，避免下载过程中断电或空间不足。"
                }
            });

            rules.Add(new Rule
            {
                Id = "graphics_driver",
                Category = "graphics",
                Title = "显卡驱动 / OpenGL 环境问题",
                Patterns = new[]
                {
                    new Regex(@"LWJGLException", Opt),
                    new Regex(@"Pixel format not accelerated", Opt),
                    new Regex(@"Failed to create display", Opt),
                    new Regex(@"GLFW error", Opt),
                    new Regex(@"driver does not appear to support OpenGL", Opt),
                    new Regex(@"Unable to initialize GLFW", Opt),
                    new Regex(@"Failed to create window", Opt),
                    new Regex(@"GL_INVALID", Opt),
                    new Regex(@"nvoglv|ig\d?dumd|atio6axx", Opt)
                },
                Cause = (hits, ctx) => "创建游戏窗口失败，通常是显卡驱动、OpenGL 支持或远程桌面环境问题：" + JoinHits(hits),
                Solutions = new[]
                {
                    "更新显卡驱动（NVIDIA/AMD/Intel 官网驱动，不要用系统自带通用驱动）。",
                    "不要在远程桌面/虚拟机中运行游戏，改用本机桌面。",
                    "笔记本双显卡请强制游戏使用独立显卡。",
                    "安装/修复 OpenGL 运行库，或尝试更换游戏渲染模式。"
                }
            });

            rules.Add(new Rule
            {
                Id = "file_access",
                Category = "file_access",
                Title = "文件被占用或没有写入权限",
                Patterns = new[]
                {
                    new Regex(@"AccessDeniedException", Opt),
                    new Regex(@"Permission denied", Opt),
                    new Regex(@"另一个程序正在使用此文件", Opt),
                    new Regex(@"The process cannot access the file", Opt),
                    new Regex(@"java\.io\.IOException", Opt)
                },
                Cause = (hits, ctx) => "游戏无法读写文件（被占用或权限不足）：" + JoinHits(hits),
                Solutions = new[]
                {
                    "关闭其他启动器/游戏实例，以及正在扫描 .minecraft 的杀毒软件。",
                    "不要把游戏放在 C:\\Program Files 等受保护目录，建议放在用户目录下。",
                    "以管理员身份运行启动器，或为 .minecraft 目录授予写入权限。"
                }
            });

            rules.Add(new Rule
            {
                Id = "auth",
                Category = "auth",
                Title = "账号验证失败",
                Patterns = new[]
                {
                    new Regex(@"Invalid credentials", Opt),
                    new Regex(@"AuthenticationException", Opt),
                    new Regex(@"Failed to verify username", Opt),
                    new Regex(@"Authlib", Opt),
                    new Regex(@"invalid token", Opt)
                },
                Cause = (hits, ctx) => "登录凭据无效或会话过期：" + JoinHits(hits),
                Solutions = new[]
                {
                    "重新登录正版账号，刷新 access token。",
                    "使用离线模式启动（player/uuid 使用离线值）。",
                    "检查网络是否能访问 Mojang 验证服务器。"
                },
                Confidence = "medium"
            });

            return rules;
        }
    }
}