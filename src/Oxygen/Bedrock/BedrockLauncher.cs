using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Oxygen.Bedrock
{
    /// <summary>基岩版启动设置。</summary>
    public class BedrockLaunchSettings
    {
        public string VersionId { get; set; }

        /// <summary>额外启动参数（空格分隔）。</summary>
        public string ExtraArgs { get; set; }

        /// <summary>是否静默启动（-silent）。</summary>
        public bool Silent { get; set; }

        /// <summary>直接进入的服务器地址（host:port），可选。</summary>
        public string ServerUri { get; set; }

        /// <summary>启动后等待的日志目录（默认商店版日志目录）。</summary>
        public string LogDir { get; set; }
    }

    /// <summary>基岩版进程会话：启动、监控、退出后自动解析日志。</summary>
    public class BedrockSession : IDisposable
    {
        private readonly TaskCompletionSource<BedrockDiagnosis> _completion =
            new TaskCompletionSource<BedrockDiagnosis>();

        public Process Process { get; private set; }
        public BedrockLaunchPlan Plan { get; private set; }
        public string LogDir { get; private set; }

        public Task<BedrockDiagnosis> ExitTask => _completion.Task;
        public bool HasExited => Process != null && Process.HasExited;
        public int ExitCode { get; private set; }

        internal BedrockSession(BedrockLaunchPlan plan, string logDir)
        {
            Plan = plan;
            LogDir = logDir;
        }

        internal void Start()
        {
            var psi = new ProcessStartInfo
            {
                FileName = Plan.Executable,
                Arguments = Plan.UseUwpActivation ? "" : Util.BuildArgs(Plan.Arguments),
                WorkingDirectory = Plan.WorkingDirectory ?? "",
                UseShellExecute = Plan.UseUwpActivation,
                CreateNoWindow = false
            };
            if (Plan.UseUwpActivation) psi.Arguments = "shell:AppsFolder\\" + Plan.AppUserModelId;

            if (Plan.Environment != null)
            {
                foreach (var kv in Plan.Environment)
                    if (!string.IsNullOrEmpty(kv.Key)) psi.EnvironmentVariables[kv.Key] = kv.Value ?? "";
            }

            Process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            Process.Exited += (s, e) => Complete(false);
            Process.Start();

            // UWP 激活时 explorer 会立即退出，需要等待真正的游戏进程
            if (Plan.UseUwpActivation)
                WaitForGameProcessAsync();
            else if (Process.HasExited)
                Complete(true);
        }

        private async void WaitForGameProcessAsync()
        {
            try
            {
                var game = await Task.Run(async () =>
                {
                    for (var i = 0; i < 60; i++)
                    {
                        var p = FindGameProcess();
                        if (p != null) return p;
                        await Task.Delay(1000);
                    }
                    return null;
                }).ConfigureAwait(false);

                if (game == null)
                {
                    Complete(true);
                    return;
                }
                game.EnableRaisingEvents = true;
                game.Exited += (s, e) => Complete(true);
                if (game.HasExited) Complete(true);
            }
            catch
            {
                Complete(true);
            }
        }

        private static Process FindGameProcess()
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (string.Equals(p.ProcessName, "Minecraft.Windows", StringComparison.OrdinalIgnoreCase))
                        return p;
                }
                catch { }
            }
            return null;
        }

        private void Complete(bool crashed)
        {
            try { ExitCode = Process != null && Process.HasExited ? Process.ExitCode : 0; }
            catch { ExitCode = 0; }

            BedrockDiagnosis diag;
            try { diag = BedrockCrashAnalyzer.AnalyzeLatest(LogDir, crashed); }
            catch (Exception ex) { diag = new BedrockDiagnosis { Crashed = crashed, Summary = "解析日志失败：" + ex.Message }; }
            _completion.TrySetResult(diag);
        }

        public void Kill()
        {
            try
            {
                if (Process != null && !Process.HasExited) Process.Kill();
            }
            catch { }
            try
            {
                var game = FindGameProcess();
                if (game != null) game.Kill();
            }
            catch { }
        }

        public void Dispose()
        {
            try { Process?.Dispose(); } catch { }
        }
    }

    /// <summary>基岩版启动参数构建与进程管理。</summary>
    public class BedrockLauncher
    {
        private readonly LauncherOptions _options;

        /// <summary>商店版 AppUserModelId。</summary>
        public const string StoreAppUserModelId = "Microsoft.MinecraftUWP_8wekyb3d8bbwe!App";

        public BedrockLauncher(LauncherOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        /// <summary>构建启动计划。</summary>
        public BedrockLaunchPlan BuildPlan(BedrockVersion version, BedrockLaunchSettings settings)
        {
            if (version == null) throw new ArgumentNullException(nameof(version));
            settings = settings ?? new BedrockLaunchSettings();

            if (version.FromStore)
            {
                return new BedrockLaunchPlan
                {
                    Executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    UseUwpActivation = true,
                    AppUserModelId = string.IsNullOrEmpty(version.AppUserModelId) ? StoreAppUserModelId : version.AppUserModelId,
                    WorkingDirectory = version.InstallDirectory,
                    Arguments = new List<string>()
                };
            }

            var exe = BedrockVersionProvider.FindExecutable(version.InstallDirectory);
            if (exe == null)
                throw new IOException("未找到 Minecraft.Windows.exe：" + version.InstallDirectory);

            var loaderExe = Path.Combine(version.InstallDirectory, "bedrock_server_mod.exe");
            if (File.Exists(loaderExe)) exe = loaderExe;

            var args = new List<string>();
            if (settings.Silent) args.Add("-silent");
            if (!string.IsNullOrWhiteSpace(settings.ExtraArgs))
                args.AddRange(SplitArgs(settings.ExtraArgs));

            return new BedrockLaunchPlan
            {
                Executable = exe,
                Arguments = args,
                WorkingDirectory = version.InstallDirectory,
                UseUwpActivation = false
            };
        }

        /// <summary>启动基岩版并返回可监控会话。</summary>
        public BedrockSession Launch(BedrockLaunchPlan plan, string logDir = null)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            var session = new BedrockSession(plan, logDir ?? BedrockCrashAnalyzer.DefaultLogDir());
            try { session.Start(); }
            catch (Exception ex)
            {
                // 启动失败也返回会话，诊断信息通过 ExitTask 给出
                Debug.WriteLine("[Bedrock] 启动失败: " + ex.Message);
            }
            return session;
        }

        private static IEnumerable<string> SplitArgs(string s)
        {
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
    }
}