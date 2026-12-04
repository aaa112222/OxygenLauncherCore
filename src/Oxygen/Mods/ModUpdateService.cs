using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Oxygen.Mods;

namespace Oxygen
{
    /// <summary>一个已安装 Mod 的更新提示。</summary>
    public class ModUpdateInfo
    {
        public string FileName { get; set; }
        public string ModId { get; set; }
        public string Name { get; set; }
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public string LatestVersionId { get; set; }
        public string ProjectId { get; set; }
        public string DownloadUrl { get; set; }
        public string DownloadFileName { get; set; }
        public string Sha1 { get; set; }
        public string Changelog { get; set; }

        public string ToText()
        {
            return (Name ?? FileName) + "：" + CurrentVersion + " → " + LatestVersion;
        }
    }

    /// <summary>模组更新检查结果（只提示，不强制更新）。</summary>
    public class ModUpdateReport
    {
        public List<ModUpdateInfo> Updates { get; set; } = new List<ModUpdateInfo>();
        public List<string> Errors { get; set; } = new List<string>();

        public bool HasUpdates { get { return Updates.Count > 0; } }

        public string ToText()
        {
            if (Updates.Count == 0)
                return Errors.Count == 0 ? "模组更新检查：全部为最新版本" : "模组更新检查：未发现更新（" + Errors.Count + " 个模组无法查询）";
            var sb = new System.Text.StringBuilder();
            sb.Append("模组更新检查：发现 ").Append(Updates.Count).Append(" 个可更新");
            foreach (var u in Updates) sb.Append(Environment.NewLine).Append("  ").Append(u.ToText());
            return sb.ToString();
        }
    }

    /// <summary>缺失前置的自动补全结果。</summary>
    public class DependencyInstallResult
    {
        public List<string> Installed { get; set; } = new List<string>();
        public List<string> Failed { get; set; } = new List<string>();

        public bool Ok { get { return Failed.Count == 0; } }

        public string ToText()
        {
            if (Installed.Count == 0 && Failed.Count == 0) return "前置补全：没有缺失的前置";
            var sb = new System.Text.StringBuilder();
            sb.Append("前置补全：成功 ").Append(Installed.Count).Append(" 个");
            foreach (var f in Installed) sb.Append(Environment.NewLine).Append("  已安装 ").Append(f);
            foreach (var f in Failed) sb.Append(Environment.NewLine).Append("  失败 ").Append(f);
            return sb.ToString();
        }
    }

    /// <summary>
    /// 模组更新检查与缺失前置自动补全。
    /// 更新检查只返回提示信息，是否更新由用户决定；前置补全会按当前游戏版本/加载器查询 Modrinth 并下载到 mods 目录。
    /// </summary>
    public class ModUpdateService
    {
        private readonly ModrinthClient _modrinth;
        private readonly Downloader _downloader;

        public ModUpdateService(ModrinthClient modrinth, Downloader downloader)
        {
            _modrinth = modrinth ?? throw new ArgumentNullException(nameof(modrinth));
            _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        }

        /// <summary>
        /// 检查已安装 Mod 是否有更新。按 ModId 在 Modrinth 查询适配当前游戏版本与加载器的最新版本，
        /// 仅当版本号更新时记入结果，不做任何下载或替换。
        /// </summary>
        public async Task<ModUpdateReport> CheckUpdatesAsync(ModPreflightResult preflight, string loader, string gameVersion,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            var report = new ModUpdateReport();
            if (preflight == null || preflight.Mods.Count == 0) return report;

            foreach (var mod in preflight.Mods)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(mod.ModId)) continue;

                try
                {
                    progress?.Report("检查 " + mod.FileName);
                    var versions = await _modrinth.GetVersionsAsync(mod.ModId, loader, gameVersion, ct).ConfigureAwait(false);
                    var latest = PickLatest(versions);
                    if (latest == null) continue;
                    if (string.IsNullOrEmpty(latest.VersionNumber)) continue;
                    if (VersionRanges.Compare(latest.VersionNumber, mod.Version ?? "0") <= 0) continue;

                    var file = latest.Files?.FirstOrDefault(f => f.Primary) ?? latest.Files?.FirstOrDefault();
                    report.Updates.Add(new ModUpdateInfo
                    {
                        FileName = mod.FileName,
                        ModId = mod.ModId,
                        Name = mod.Name,
                        CurrentVersion = mod.Version,
                        LatestVersion = latest.VersionNumber,
                        LatestVersionId = latest.Id,
                        ProjectId = latest.ProjectId,
                        DownloadUrl = file?.Url,
                        DownloadFileName = file?.Filename,
                        Sha1 = file?.Hashes != null && file.Hashes.ContainsKey("sha1") ? file.Hashes["sha1"] : null,
                        Changelog = latest.Changelog
                    });
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    report.Errors.Add(mod.FileName + ": " + ex.Message);
                }
            }

            progress?.Report(report.ToText());
            return report;
        }

        /// <summary>下载并安装某个更新（旧文件按 &lt;原名&gt;.old 保留，不直接删除）。</summary>
        public async Task<string> ApplyUpdateAsync(ModUpdateInfo update, string modsDir,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            if (update == null) throw new ArgumentNullException(nameof(update));
            if (string.IsNullOrEmpty(update.DownloadUrl)) throw new InvalidOperationException("该更新没有可下载文件");

            Util.EnsureDirectory(modsDir);
            var fileName = Util.SafeFileName(string.IsNullOrEmpty(update.DownloadFileName)
                ? update.ModId + "-" + update.LatestVersion + ".jar"
                : update.DownloadFileName);
            var dest = Path.Combine(modsDir, fileName);

            progress?.Report("下载更新 " + fileName);
            await _downloader.DownloadAsync(update.DownloadUrl, dest, update.Sha1, ct).ConfigureAwait(false);

            // 旧文件改名保留，避免误删用户文件
            var old = Path.Combine(modsDir, update.FileName ?? "");
            if (File.Exists(old) && !string.Equals(Path.GetFullPath(old), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var backup = old + ".old";
                    if (File.Exists(backup)) File.Delete(backup);
                    File.Move(old, backup);
                    progress?.Report("旧版本已保留为 " + Path.GetFileName(backup));
                }
                catch (Exception ex)
                {
                    progress?.Report("旧版本重命名失败（已保留原文件）: " + ex.Message);
                }
            }

            return dest;
        }

        /// <summary>
        /// 按预校验结果补全缺失的必需前置：查询 Modrinth 适配当前游戏版本与加载器的最新版本并下载到 mods 目录。
        /// 下载完成后可用 rescan 重新扫描 mods 目录，继续补全新前置自身缺失的前置，
        /// 最多循环 maxRounds 轮；已尝试过的 ModId 不会重复下载，因此前置互相依赖（循环）也会自动终止。
        /// 返回实际安装与失败的清单。
        /// </summary>
        public async Task<DependencyInstallResult> InstallMissingDependenciesAsync(ModPreflightResult preflight,
            string loader, string gameVersion, string modsDir, IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken), Func<ModPreflightResult> rescan = null,
            int maxRounds = 6)
        {
            var result = new DependencyInstallResult();
            if (preflight == null) return result;

            var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var current = preflight;

            Util.EnsureDirectory(modsDir);
            for (int round = 1; round <= Math.Max(1, maxRounds); round++)
            {
                var missing = CollectMissingDependencies(current)
                    .Where(m => !attempted.Contains(m))
                    .ToList();
                if (missing.Count == 0) break;

                if (round > 1)
                    progress?.Report("第 " + round + " 轮：发现 " + missing.Count + " 个新缺失前置");

                foreach (var dep in missing)
                {
                    ct.ThrowIfCancellationRequested();
                    attempted.Add(dep);
                    try
                    {
                        progress?.Report("查找前置 " + dep);
                        var versions = await _modrinth.GetVersionsAsync(dep, loader, gameVersion, ct).ConfigureAwait(false);
                        var latest = PickLatest(versions);
                        if (latest == null)
                        {
                            result.Failed.Add(dep + "（未找到适配 " + gameVersion + " / " + loader + " 的版本）");
                            continue;
                        }

                        var file = latest.Files?.FirstOrDefault(f => f.Primary) ?? latest.Files?.FirstOrDefault();
                        if (file == null)
                        {
                            result.Failed.Add(dep + "（该版本没有可下载文件）");
                            continue;
                        }

                        var fileName = Util.SafeFileName(file.Filename);
                        var dest = Path.Combine(modsDir, fileName);
                        progress?.Report("下载前置 " + fileName);
                        await _downloader.DownloadAsync(file.Url, dest,
                            file.Hashes != null && file.Hashes.ContainsKey("sha1") ? file.Hashes["sha1"] : null, ct).ConfigureAwait(false);
                        result.Installed.Add(fileName);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        result.Failed.Add(dep + "（" + ex.Message + "）");
                    }
                }

                if (rescan == null) break;

                progress?.Report("重新扫描 mods 目录，检查新装前置自身的依赖 ...");
                try { current = rescan() ?? new ModPreflightResult(); }
                catch (Exception ex)
                {
                    result.Failed.Add("重新扫描失败（" + ex.Message + "）");
                    break;
                }

                var remaining = CollectMissingDependencies(current).Where(m => !attempted.Contains(m)).ToList();
                if (remaining.Count == 0) break;
                if (round == Math.Max(1, maxRounds))
                {
                    foreach (var dep in remaining)
                        result.Failed.Add(dep + "（前置依赖层数过多或存在循环，已停止自动补全）");
                }
            }

            progress?.Report(result.ToText());
            return result;
        }

        /// <summary>从预校验结果中提取缺失的必需前置 ModId（去重）。</summary>
        public static List<string> CollectMissingDependencies(ModPreflightResult preflight)
        {
            var present = new HashSet<string>(
                preflight.Mods.Where(m => !string.IsNullOrEmpty(m.ModId)).Select(m => m.ModId),
                StringComparer.OrdinalIgnoreCase);
            var missing = new List<string>();
            foreach (var mod in preflight.Mods)
            {
                foreach (var dep in mod.Dependencies)
                {
                    if (!dep.Required || string.IsNullOrEmpty(dep.ModId)) continue;
                    if (present.Contains(dep.ModId)) continue;
                    if (!missing.Contains(dep.ModId, StringComparer.OrdinalIgnoreCase)) missing.Add(dep.ModId);
                }
            }
            return missing;
        }

        private static ModrinthVersion PickLatest(List<ModrinthVersion> versions)
        {
            if (versions == null || versions.Count == 0) return null;
            return versions
                .Where(v => string.Equals(v.VersionType, "release", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(v => v.VersionNumber, Comparer<string>.Create(VersionRanges.Compare))
                .FirstOrDefault()
                ?? versions.OrderByDescending(v => v.VersionNumber, Comparer<string>.Create(VersionRanges.Compare)).First();
        }
    }
}