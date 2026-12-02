using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Oxygen.Bedrock
{
    /// <summary>
    /// 基岩版日志/崩溃解析。基岩版没有 crash-reports，错误散落在
    /// %LOCALAPPDATA%\Packages\Microsoft.MinecraftUWP_8wekyb3d8bbwe\LocalState\logs 下的 .log 文件里。
    /// </summary>
    public static class BedrockCrashAnalyzer
    {
        private const string StorePackageName = "Microsoft.MinecraftUWP_8wekyb3d8bbwe";

        public static string DefaultLogDir()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "Packages", StorePackageName, "LocalState", "logs");
        }

        public static string LatestLogPath(string logDir = null)
        {
            var dir = string.IsNullOrEmpty(logDir) ? DefaultLogDir() : logDir;
            if (!Directory.Exists(dir)) return null;
            return Directory.GetFiles(dir, "*.log").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }

        public static BedrockDiagnosis Analyze(IEnumerable<string> lines, string logPath = null, bool crashed = false)
        {
            var diag = new BedrockDiagnosis { LogPath = logPath, Crashed = crashed };
            var text = string.Join("\n", lines ?? new List<string>());

            AddIf(diag, text, @"(?i)\bout of memory\b|\bstd::bad_alloc\b|\ballocation failed\b",
                "内存不足", "游戏内存不足", "关闭后台程序，或在启动设置里降低视野/渲染距离");

            AddIf(diag, text, @"(?i)assertion failed|Assert_Fail|__assert",
                "断言失败", "游戏内部断言失败，通常是附加包或游戏文件损坏",
                "移除最近安装的附加包/资源包，或校验游戏文件");

            AddIf(diag, text, @"(?i)failed to load (behavior|resource) pack|pack .* (is invalid|could not be (loaded|opened))",
                "附加包错误", "资源包/行为包加载失败",
                "检查 resource_packs / behavior_packs 中的包是否完整、manifest.json 是否有效");

            AddIf(diag, text, @"(?i)unhandled exception|crash signal|terminate called|stack trace",
                "未处理异常", "游戏抛出未处理异常导致退出",
                "更新显卡驱动；如仍崩溃，尝试关闭光线追踪/实验性功能");

            AddIf(diag, text, @"(?i)d3d|dxgi|direct3d|device removed|gpu (crash|hang)",
                "图形设备", "图形接口（D3D/DXGI）异常，常见于驱动过旧或显卡超频",
                "更新显卡驱动，关闭超频与叠加层");

            AddIf(diag, text, @"(?i)access (is )?denied|unauthorized|0x80070005",
                "权限问题", "文件访问被拒绝",
                "以管理员身份运行，或检查安装目录权限");

            AddIf(diag, text, @"(?i)failed to (connect|join)|connection (timed out|lost)|disconnected",
                "网络问题", "多人游戏连接失败或断开",
                "检查网络与代理设置，确认 Xbox Live 可访问");

            AddIf(diag, text, @"(?i)version mismatch|incompatible (client|server) version",
                "版本不匹配", "客户端与服务器版本不一致",
                "把游戏更新到与服务器相同的版本");

            diag.Summary = diag.Issues.Count == 0
                ? (crashed ? "游戏异常退出，但日志中未匹配到已知错误特征" : "未检测到明显异常")
                : "检测到 " + diag.Issues.Count + " 个可能原因";
            return diag;
        }

        public static BedrockDiagnosis AnalyzeLatest(string logDir = null, bool crashed = false)
        {
            var path = LatestLogPath(logDir);
            if (path == null)
                return new BedrockDiagnosis
                {
                    Crashed = crashed,
                    Summary = "未找到基岩版日志（" + (string.IsNullOrEmpty(logDir) ? DefaultLogDir() : logDir) + "）"
                };
            try
            {
                var lines = File.ReadAllLines(path, Encoding.UTF8);
                return Analyze(lines, path, crashed);
            }
            catch (Exception ex)
            {
                return new BedrockDiagnosis { Crashed = crashed, Summary = "读取日志失败：" + ex.Message, LogPath = path };
            }
        }

        private static void AddIf(BedrockDiagnosis diag, string text, string pattern, string kind, string message, string solution)
        {
            var match = Regex.Match(text, pattern);
            if (!match.Success) return;
            diag.Issues.Add(new BedrockIssue
            {
                Kind = kind,
                Message = message,
                Solution = solution,
                Sample = SampleLine(text, match.Index)
            });
        }

        private static string SampleLine(string text, int index)
        {
            var start = text.LastIndexOf('\n', Math.Max(0, index - 1));
            var end = text.IndexOf('\n', index);
            if (start < 0) start = 0;
            if (end < 0) end = text.Length;
            var line = text.Substring(start, end - start).Trim();
            return line.Length > 200 ? line.Substring(0, 200) + "…" : line;
        }
    }
}