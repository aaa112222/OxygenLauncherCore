using System;
using System.Collections.Generic;
using System.Text;

namespace Oxygen
{
    /// <summary>崩溃/启动失败的诊断结果，可直接 JSON 序列化给前端。</summary>
    public class DiagnosisResult
    {
        /// <summary>命中的规则 id；未命中任何规则时为 unknown。</summary>
        public string RuleId { get; set; } = "unknown";

        /// <summary>分类：java_mismatch / out_of_memory / mod_conflict / missing_dependency / ...</summary>
        public string Category { get; set; } = "unknown";

        /// <summary>面向用户的一句话结论。</summary>
        public string Title { get; set; } = "未知原因导致崩溃";

        /// <summary>具体原因说明（含日志中提取到的关键信息）。</summary>
        public string Cause { get; set; }

        /// <summary>可执行的解决方案，按优先级排列。</summary>
        public List<string> Solutions { get; set; } = new List<string>();

        /// <summary>命中的日志片段（最多若干行），便于用户/开发者确认。</summary>
        public List<string> Evidence { get; set; } = new List<string>();

        /// <summary>置信度：high / medium / low。</summary>
        public string Confidence { get; set; } = "low";

        /// <summary>是否匹配到了已知特征。</summary>
        public bool Matched { get; set; }

        /// <summary>本次运行日志文件路径。</summary>
        public string LogPath { get; set; }

        /// <summary>可整体打包分享的诊断报告路径（由 GameSession/CLI 填充）。</summary>
        public string ReportPath { get; set; }

        /// <summary>固定提示：求助必须发送日志而不是截图。</summary>
        public string ShareHint { get; set; } = DefaultShareHint;

        public const string DefaultShareHint =
            "如需寻求帮助，请发送游戏运行日志文件（Oxygen 报告中包含完整日志），不要只发送窗口截图——截图无法定位问题。";

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("诊断结果: " + Title);
            if (!string.IsNullOrEmpty(Cause)) sb.AppendLine("原因: " + Cause);
            if (Solutions.Count > 0)
            {
                sb.AppendLine("解决方案:");
                for (int i = 0; i < Solutions.Count; i++) sb.AppendLine("  " + (i + 1) + ". " + Solutions[i]);
            }
            if (Evidence.Count > 0)
            {
                sb.AppendLine("日志证据:");
                foreach (var e in Evidence) sb.AppendLine("  " + e);
            }
            if (!string.IsNullOrEmpty(LogPath)) sb.AppendLine("运行日志: " + LogPath);
            if (!string.IsNullOrEmpty(ReportPath)) sb.AppendLine("诊断报告: " + ReportPath);
            sb.AppendLine(ShareHint);
            return sb.ToString().TrimEnd();
        }
    }
}