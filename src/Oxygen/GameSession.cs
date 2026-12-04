using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Oxygen.Diagnostics;

namespace Oxygen
{
    /// <summary>游戏退出报告：前端可直接展示（结论 + 解决方案 + 日志路径）。</summary>
    public class GameExitReport
    {
        public string VersionId { get; set; }
        public int ExitCode { get; set; }
        public bool Crashed { get; set; }
        public bool StartFailed { get; set; }
        public double DurationSeconds { get; set; }
        public string LogPath { get; set; }
        public string ReportPath { get; set; }

        /// <summary>结构化启动记录（launch-*.json）路径。</summary>
        public string LaunchLogPath { get; set; }
        public DiagnosisResult Diagnosis { get; set; }

        public string Summary
        {
            get
            {
                if (StartFailed) return "启动失败：" + (Diagnosis?.Title ?? "未知原因");
                if (Crashed) return "游戏崩溃：" + (Diagnosis?.Title ?? "未知原因导致崩溃");
                return "游戏已正常退出";
            }
        }

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Summary);
            sb.AppendLine("退出码: " + ExitCode + "，运行时长: " + DurationSeconds.ToString("F1") + " 秒");
            if (Diagnosis != null) sb.AppendLine(Diagnosis.ToText());
            if (!string.IsNullOrEmpty(LogPath)) sb.AppendLine("运行日志: " + LogPath);
            if (!string.IsNullOrEmpty(LaunchLogPath)) sb.AppendLine("启动记录: " + LaunchLogPath);
            if (!string.IsNullOrEmpty(ReportPath)) sb.AppendLine("诊断报告: " + ReportPath);
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// 一次游戏运行会话：实时输出事件、退出后的自动诊断与日志报告。
    /// 客户端只需订阅 OutputReceived / Exited，或在 ExitTask 上等待结果。
    /// </summary>
    public class GameSession : IDisposable
    {
        private readonly List<string> _lines = new List<string>();
        private readonly object _lock = new object();
        private readonly TaskCompletionSource<GameExitReport> _completion = new TaskCompletionSource<GameExitReport>();
        private readonly LauncherOptions _options;
        private readonly JavaResolver.JavaSelection _java;
        private StreamWriter _writer;
        private DateTime _startedAt;
        private int _exitCode;
        private bool _completed;
        private LaunchLogRecord _launchRecord;

        public Process Process { get; }
        public LaunchPlan Plan { get; }
        public string VersionId { get; }
        public string GameDir { get; }
        public string LogPath { get; }

        /// <summary>本次启动的结构化记录（&lt;logs&gt;/launch-*.json），退出后含诊断结论。</summary>
        public string LaunchLogPath { get; private set; }

        public event Action<string> OutputReceived;
        public event Action<GameExitReport> Exited;

        public Task<GameExitReport> ExitTask => _completion.Task;
        public bool HasExited => Process != null && Process.HasExited;
        public int ExitCode => _exitCode;

        internal GameSession(Process process, LaunchPlan plan, string versionId, string logPath,
            LauncherOptions options, JavaResolver.JavaSelection java)
        {
            Process = process;
            Plan = plan;
            VersionId = versionId;
            LogPath = logPath;
            GameDir = plan.WorkingDirectory;
            _options = options;
            _java = java;
        }

        internal void Start()
        {
            _startedAt = DateTime.Now;
            Util.EnsureDirectory(Path.GetDirectoryName(LogPath));
            _writer = new StreamWriter(LogPath, false, new UTF8Encoding(false)) { AutoFlush = true };
            WriteLaunchLogStart();

            Process.Exited += OnProcessExited;
            Process.OutputDataReceived += (s, e) => { if (e.Data != null) Append(e.Data, false); };
            Process.ErrorDataReceived += (s, e) => { if (e.Data != null) Append(e.Data, true); };

            Process.Start();
            Process.BeginOutputReadLine();
            Process.BeginErrorReadLine();
        }

        internal void MarkStartFailed(Exception ex)
        {
            _startedAt = DateTime.Now;
            WriteLaunchLogStart();
            var ctx = BuildContext();
            ctx.StartFailed = true;
            var diag = CrashAnalyzer.AnalyzeStartFailure(ex, ctx);
            Append("[启动失败] " + ex.Message, true);
            Complete(-1, true, diag);
        }

        /// <summary>启动瞬间落盘一条结构化记录（含完整命令行），退出时再补全结果。</summary>
        private void WriteLaunchLogStart()
        {
            try
            {
                var logDir = Path.GetDirectoryName(LogPath);
                LaunchLogPath = LaunchLog.CreatePath(logDir, VersionId);
                _launchRecord = new LaunchLogRecord
                {
                    VersionId = VersionId,
                    InstanceId = Path.GetFileName(GameDir?.TrimEnd(Path.DirectorySeparatorChar) ?? ""),
                    GameDirectory = GameDir,
                    JavaPath = Plan?.JavaExecutable,
                    JavaMajor = _java?.Runtime != null ? _java.Runtime.MajorVersion : 0,
                    MainClass = Plan?.MainClass,
                    ClassPath = Plan?.ClassPath,
                    JvmArgs = Plan?.JvmArgs?.ToList() ?? new List<string>(),
                    GameArgs = Plan?.GameArgs?.ToList() ?? new List<string>(),
                    MinMemoryMb = Plan?.MinMemoryMb ?? 0,
                    MaxMemoryMb = Plan?.MaxMemoryMb ?? 0,
                    StartedAt = _startedAt,
                    LogPath = LogPath
                };
                LaunchLog.Write(LaunchLogPath, _launchRecord);
            }
            catch
            {
                LaunchLogPath = null;
            }
        }

        /// <summary>退出后补全结构化记录（退出码 / 时长 / 诊断结论）。</summary>
        private void WriteLaunchLogEnd(GameExitReport report)
        {
            if (string.IsNullOrEmpty(LaunchLogPath) || _launchRecord == null || report == null) return;
            try
            {
                _launchRecord.ExitedAt = DateTime.Now;
                _launchRecord.ExitCode = report.ExitCode;
                _launchRecord.Crashed = report.Crashed;
                _launchRecord.StartFailed = report.StartFailed;
                _launchRecord.DurationSeconds = report.DurationSeconds;
                _launchRecord.LogPath = report.LogPath;
                _launchRecord.ReportPath = report.ReportPath;
                if (report.Diagnosis != null)
                {
                    _launchRecord.DiagnosisTitle = report.Diagnosis.Title;
                    _launchRecord.DiagnosisCategory = report.Diagnosis.Category;
                    _launchRecord.DiagnosisSolution = report.Diagnosis.Solutions != null
                        ? string.Join("；", report.Diagnosis.Solutions)
                        : null;
                }
                LaunchLog.Write(LaunchLogPath, _launchRecord);
                LaunchLog.Prune(Path.GetDirectoryName(LaunchLogPath));
            }
            catch { }
        }

        private void Append(string line, bool isError)
        {
            lock (_lock)
            {
                _lines.Add(line);
                if (_lines.Count > 6000) _lines.RemoveRange(0, _lines.Count - 6000);
                try { _writer?.WriteLine(line); } catch { }
            }
            try { OutputReceived?.Invoke(line); } catch { }
        }

        private void OnProcessExited(object sender, EventArgs e)
        {
            try { Process.WaitForExit(); } catch { }
            var code = 0;
            try { code = Process.ExitCode; } catch { }
            Complete(code, false, null);
        }

        private void Complete(int exitCode, bool startFailed, DiagnosisResult presetDiagnosis)
        {
            lock (_lock)
            {
                if (_completed) return;
                _completed = true;
            }

            _exitCode = exitCode;
            try { _writer?.Flush(); _writer?.Dispose(); } catch { }

            var ctx = BuildContext();
            ctx.ExitCode = exitCode;
            ctx.StartFailed = startFailed;

            var diagnosis = presetDiagnosis ?? CrashAnalyzer.AnalyzeExit(exitCode, CollectAllLines(), ctx);
            var reportPath = GameLogs.ExportReport(GameDir, LogPath, diagnosis, ctx, _options, Snapshot());
            if (!string.IsNullOrEmpty(reportPath)) diagnosis.ReportPath = reportPath;

            var crashed = startFailed || exitCode != 0 ||
                          (diagnosis != null && diagnosis.Matched && diagnosis.Category != "normal");

            var report = new GameExitReport
            {
                VersionId = VersionId,
                ExitCode = exitCode,
                Crashed = crashed,
                StartFailed = startFailed,
                DurationSeconds = (DateTime.Now - _startedAt).TotalSeconds,
                LogPath = LogPath,
                ReportPath = reportPath,
                LaunchLogPath = LaunchLogPath,
                Diagnosis = diagnosis
            };

            WriteLaunchLogEnd(report);

            try { Exited?.Invoke(report); } catch { }
            _completion.TrySetResult(report);
        }

        private List<string> CollectAllLines()
        {
            var lines = Snapshot().ToList();
            try
            {
                lines.AddRange(GameLogs.ReadLatestLog(GameDir));
                lines.AddRange(GameLogs.ReadAllCrashReports(GameDir));
            }
            catch { }
            return lines;
        }

        public IReadOnlyList<string> Snapshot()
        {
            lock (_lock) return _lines.ToList();
        }

        public IReadOnlyList<string> Tail(int count)
        {
            lock (_lock) return _lines.Skip(Math.Max(0, _lines.Count - count)).ToList();
        }

        public CrashContext BuildContext()
        {
            return new CrashContext
            {
                VersionId = VersionId,
                GameDir = GameDir,
                ExitCode = _exitCode,
                LogPath = LogPath,
                RequiredJava = _java != null ? _java.RequiredMajor : 0,
                ActualJava = _java?.Runtime != null ? _java.Runtime.MajorVersion : 0,
                MaxMemoryMb = Plan?.MaxMemoryMb ?? 0,
                ModFiles = SafeModFiles()
            };
        }

        private List<string> SafeModFiles()
        {
            try
            {
                var dir = _options != null ? _options.ModsDirFor(VersionId) : Path.Combine(GameDir, "mods");
                if (!Directory.Exists(dir)) return new List<string>();
                return Directory.GetFiles(dir).Select(Path.GetFileName).ToList();
            }
            catch { return new List<string>(); }
        }

        public DiagnosisResult Diagnose()
        {
            var ctx = BuildContext();
            return CrashAnalyzer.AnalyzeExit(ctx.ExitCode, CollectAllLines(), ctx);
        }

        public string ExportReport(DiagnosisResult diagnosis = null)
        {
            var ctx = BuildContext();
            return GameLogs.ExportReport(GameDir, LogPath, diagnosis ?? Diagnose(), ctx, _options, Snapshot());
        }

        public GameExitReport WaitForExit()
        {
            return ExitTask.GetAwaiter().GetResult();
        }

        public void Kill()
        {
            try { if (Process != null && !Process.HasExited) Process.Kill(); } catch { }
        }

        public void Dispose()
        {
            try { _writer?.Dispose(); } catch { }
            try { Process?.Dispose(); } catch { }
        }
    }
}