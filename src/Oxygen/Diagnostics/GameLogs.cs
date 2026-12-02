using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Oxygen
{
    /// <summary>
    /// 游戏日志读取与诊断报告导出。报告是一份纯文本文件，用户可直接把它发给开发者，
    /// 避免只发窗口截图导致无法定位问题。
    /// </summary>
    public static class GameLogs
    {
        public static string LogsDir(string gameDir) => Path.Combine(gameDir, "logs");

        public static string LatestLogPath(string gameDir) => Path.Combine(LogsDir(gameDir), "latest.log");

        public static string ReportsDir(string gameDir) => Path.Combine(gameDir, "Oxygen", "reports");

        public static string LatestCrashReportPath(string gameDir)
        {
            try
            {
                var dir = Path.Combine(gameDir, "crash-reports");
                if (!Directory.Exists(dir)) return null;
                var files = Directory.GetFiles(dir, "crash-*.txt").OrderByDescending(File.GetLastWriteTime).ToList();
                return files.Count > 0 ? files[0] : null;
            }
            catch { return null; }
        }

        public static List<string> ReadLatestLog(string gameDir)
        {
            return ReadTail(LatestLogPath(gameDir), 4000);
        }

        public static List<string> ReadCrashReport(string gameDir)
        {
            return ReadTail(LatestCrashReportPath(gameDir), 2000);
        }

        public static List<string> ReadAllCrashReports(string gameDir)
        {
            var list = new List<string>();
            try
            {
                var dir = Path.Combine(gameDir, "crash-reports");
                if (!Directory.Exists(dir)) return list;
                foreach (var f in Directory.GetFiles(dir, "crash-*.txt").OrderByDescending(File.GetLastWriteTime).Take(3))
                    list.AddRange(ReadTail(f, 1000));
            }
            catch { }
            return list;
        }

        public static List<string> ReadTail(string path, int maxLines)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return list;
            try
            {
                var lines = File.ReadAllLines(path, Encoding.UTF8);
                var start = Math.Max(0, lines.Length - maxLines);
                for (int i = start; i < lines.Length; i++) list.Add(lines[i]);
            }
            catch { }
            return list;
        }

        /// <summary>导出可直接分享的诊断报告，返回报告文件路径。</summary>
        public static string ExportReport(string gameDir, string sessionLogPath, DiagnosisResult diagnosis,
            CrashContext context, LauncherOptions options, IEnumerable<string> extraLines = null)
        {
            try
            {
                var dir = ReportsDir(gameDir ?? ".");
                Util.EnsureDirectory(dir);
                var path = Path.Combine(dir, "report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");

                var sb = new StringBuilder();
                sb.AppendLine("Oxygen 游戏诊断报告");
                sb.AppendLine("生成时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("操作系统: " + Environment.OSVersion + " (" + Util.OsArch() + " 位)");
                sb.AppendLine("游戏目录: " + (gameDir ?? ""));
                if (context != null)
                {
                    sb.AppendLine("版本: " + context.VersionId);
                    sb.AppendLine("退出码: " + context.ExitCode + (context.StartFailed ? "（启动失败）" : ""));
                    if (context.RequiredJava > 0)
                        sb.AppendLine("所需 Java: " + context.RequiredJava + "，实际 Java: " + context.ActualJava);
                    if (context.MaxMemoryMb > 0) sb.AppendLine("内存上限: " + context.MaxMemoryMb + " MB");
                }
                sb.AppendLine("物理内存: " + MemoryAdvisor.TotalPhysicalMb() + " MB（可用 " + MemoryAdvisor.AvailablePhysicalMb() + " MB）");

                if (options != null)
                {
                    try
                    {
                        sb.AppendLine("已探测 Java:");
                        foreach (var r in JavaResolver.Discover(options))
                            sb.AppendLine("  Java " + r.MajorVersion + " " + r.DisplayVersion + " " + r.Executable);
                    }
                    catch { }

                    try
                    {
                        var modsDir = options.ModsDirFor(context?.VersionId);
                        if (Directory.Exists(modsDir))
                        {
                            var mods = Directory.GetFiles(modsDir).Select(Path.GetFileName).OrderBy(x => x).ToList();
                            sb.AppendLine("已安装模组 (" + mods.Count + "):");
                            foreach (var m in mods.Take(200)) sb.AppendLine("  " + m);
                        }
                    }
                    catch { }
                }

                sb.AppendLine();
                sb.AppendLine("===== 诊断结论 =====");
                sb.AppendLine(diagnosis != null ? diagnosis.ToText() : "（无诊断结果）");
                sb.AppendLine();

                sb.AppendLine("===== 本次运行输出 =====");
                if (!string.IsNullOrEmpty(sessionLogPath) && File.Exists(sessionLogPath))
                    foreach (var l in ReadTail(sessionLogPath, 4000)) sb.AppendLine(l);
                else if (extraLines != null)
                    foreach (var l in extraLines) sb.AppendLine(l);
                sb.AppendLine();

                sb.AppendLine("===== latest.log =====");
                foreach (var l in ReadLatestLog(gameDir)) sb.AppendLine(l);
                sb.AppendLine();

                sb.AppendLine("===== crash-reports =====");
                foreach (var l in ReadAllCrashReports(gameDir)) sb.AppendLine(l);

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                return path;
            }
            catch { return null; }
        }
    }
}