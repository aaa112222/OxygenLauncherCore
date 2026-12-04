using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace Oxygen.Diagnostics
{
    /// <summary>
    /// 一次启动的结构化记录（写入 &lt;logs&gt;/launch-*.json）。
    /// 与纯文本 game-*.log 互补：纯文本给人看，JSON 给启动器回放“怎么启动的、结果如何”。
    /// </summary>
    public class LaunchLogRecord
    {
        [JsonProperty("versionId")] public string VersionId { get; set; }
        [JsonProperty("instanceId")] public string InstanceId { get; set; }
        [JsonProperty("gameDirectory")] public string GameDirectory { get; set; }
        [JsonProperty("javaPath")] public string JavaPath { get; set; }
        [JsonProperty("javaMajor")] public int JavaMajor { get; set; }
        [JsonProperty("mainClass")] public string MainClass { get; set; }
        [JsonProperty("classPath")] public string ClassPath { get; set; }
        [JsonProperty("jvmArgs")] public List<string> JvmArgs { get; set; }
        [JsonProperty("gameArgs")] public List<string> GameArgs { get; set; }
        [JsonProperty("minMemoryMb")] public int MinMemoryMb { get; set; }
        [JsonProperty("maxMemoryMb")] public int MaxMemoryMb { get; set; }
        [JsonProperty("startedAt")] public DateTime StartedAt { get; set; }
        [JsonProperty("exitedAt")] public DateTime? ExitedAt { get; set; }
        [JsonProperty("exitCode")] public int? ExitCode { get; set; }
        [JsonProperty("crashed")] public bool Crashed { get; set; }
        [JsonProperty("startFailed")] public bool StartFailed { get; set; }
        [JsonProperty("durationSeconds")] public double DurationSeconds { get; set; }
        [JsonProperty("logPath")] public string LogPath { get; set; }
        [JsonProperty("reportPath")] public string ReportPath { get; set; }
        [JsonProperty("diagnosisTitle")] public string DiagnosisTitle { get; set; }
        [JsonProperty("diagnosisCategory")] public string DiagnosisCategory { get; set; }
        [JsonProperty("diagnosisSolution")] public string DiagnosisSolution { get; set; }

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("版本: " + (VersionId ?? "-") + (string.IsNullOrEmpty(InstanceId) ? "" : "（实例 " + InstanceId + "）"));
            sb.AppendLine("开始时间: " + StartedAt.ToString("yyyy-MM-dd HH:mm:ss"));
            if (ExitedAt.HasValue)
                sb.AppendLine("结束时间: " + ExitedAt.Value.ToString("yyyy-MM-dd HH:mm:ss") +
                              "（" + DurationSeconds.ToString("F1") + " 秒）");
            sb.AppendLine("退出码: " + (ExitCode.HasValue ? ExitCode.Value.ToString() : "-") +
                          (StartFailed ? "（启动失败）" : Crashed ? "（崩溃）" : ""));
            sb.AppendLine("Java: " + (JavaPath ?? "-") + (JavaMajor > 0 ? "（" + JavaMajor + "）" : ""));
            sb.AppendLine("内存: " + MinMemoryMb + " - " + MaxMemoryMb + " MB");
            if (!string.IsNullOrEmpty(DiagnosisTitle))
                sb.AppendLine("诊断: " + DiagnosisTitle);
            if (!string.IsNullOrEmpty(DiagnosisSolution))
                sb.AppendLine("建议: " + DiagnosisSolution);
            if (!string.IsNullOrEmpty(LogPath)) sb.AppendLine("运行日志: " + LogPath);
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>启动记录持久化：写入 / 读取 / 列举最近的启动记录。</summary>
    public static class LaunchLog
    {
        public const string FilePrefix = "launch-";

        /// <summary>生成一个不会覆盖已有文件的记录路径。</summary>
        public static string CreatePath(string logDir, string versionId)
        {
            Util.EnsureDirectory(logDir);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var safeVersion = Sanitize(versionId);
            var path = Path.Combine(logDir, FilePrefix + stamp + (string.IsNullOrEmpty(safeVersion) ? "" : "-" + safeVersion) + ".json");
            var n = 2;
            while (File.Exists(path))
                path = Path.Combine(logDir, FilePrefix + stamp + (string.IsNullOrEmpty(safeVersion) ? "" : "-" + safeVersion) + "-" + n++ + ".json");
            return path;
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (var c in name)
                sb.Append(invalid.Contains(c) ? '_' : c);
            return sb.ToString();
        }

        /// <summary>写入（覆盖）一条启动记录；失败不影响游戏启动流程。</summary>
        public static bool Write(string path, LaunchLogRecord record)
        {
            if (string.IsNullOrEmpty(path) || record == null) return false;
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Util.EnsureDirectory(dir);
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(record, Formatting.Indented), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static LaunchLogRecord Load(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                return JsonConvert.DeserializeObject<LaunchLogRecord>(File.ReadAllText(path, Encoding.UTF8));
            }
            catch
            {
                return null;
            }
        }

        /// <summary>列举最近的启动记录（按时间倒序）。</summary>
        public static List<LaunchLogRecord> ListRecent(string logDir, int max = 20)
        {
            var list = new List<LaunchLogRecord>();
            try
            {
                if (!Directory.Exists(logDir)) return list;
                foreach (var file in Directory.GetFiles(logDir, FilePrefix + "*.json")
                             .OrderByDescending(f => f)
                             .Take(Math.Max(1, max)))
                {
                    var record = Load(file);
                    if (record != null) list.Add(record);
                }
            }
            catch { }
            return list;
        }

        /// <summary>清理最早的启动记录，只保留最近 keep 条。</summary>
        public static int Prune(string logDir, int keep = 50)
        {
            int removed = 0;
            try
            {
                if (!Directory.Exists(logDir)) return 0;
                var files = Directory.GetFiles(logDir, FilePrefix + "*.json")
                    .OrderByDescending(f => f)
                    .Skip(Math.Max(1, keep))
                    .ToList();
                foreach (var f in files)
                {
                    try { File.Delete(f); removed++; } catch { }
                }
            }
            catch { }
            return removed;
        }
    }
}