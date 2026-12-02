using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Oxygen.Mods
{
    public class ModrinthLicense
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
    }

    public class ModrinthGalleryImage
    {
        [JsonProperty("url")] public string Url { get; set; }
        [JsonProperty("featured")] public bool Featured { get; set; }
        [JsonProperty("title")] public string Title { get; set; }
        [JsonProperty("description")] public string Description { get; set; }
        [JsonProperty("created")] public string Created { get; set; }
    }

    public class ModrinthDonationUrl
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("platform")] public string Platform { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
    }

    /// <summary>搜索结果条目（列表页展示用）。</summary>
    public class ModrinthProject
    {
        [JsonProperty("slug")] public string Slug { get; set; }
        [JsonProperty("title")] public string Title { get; set; }
        [JsonProperty("project_id")] public string ProjectId { get; set; }
        [JsonProperty("project_type")] public string ProjectType { get; set; }
        [JsonProperty("description")] public string Description { get; set; }
        [JsonProperty("downloads")] public long Downloads { get; set; }
        [JsonProperty("follows")] public long Follows { get; set; }
        [JsonProperty("author")] public string Author { get; set; }
        [JsonProperty("latest_version")] public string LatestVersion { get; set; }
        [JsonProperty("icon_url")] public string IconUrl { get; set; }
        [JsonProperty("gallery")] public List<string> Gallery { get; set; }
        [JsonProperty("categories")] public List<string> Categories { get; set; }
        [JsonProperty("display_categories")] public List<string> DisplayCategories { get; set; }
        [JsonProperty("versions")] public List<string> Versions { get; set; }
        [JsonProperty("client_side")] public string ClientSide { get; set; }
        [JsonProperty("server_side")] public string ServerSide { get; set; }
        [JsonProperty("license")] public string License { get; set; }
        [JsonProperty("date_created")] public string DateCreated { get; set; }
        [JsonProperty("date_modified")] public string DateModified { get; set; }

        public string Loaders { get; set; }
        public string VersionRange { get; set; }
        public string VersionRangeFamily { get; set; }

        public string VersionRangeShort => string.IsNullOrEmpty(VersionRange)
            ? VersionRanges.Format(Versions)
            : VersionRange;
        public string PublishedText => VersionRanges.FormatDate(DateCreated);
    }

    public class ModrinthSearchResult
    {
        [JsonProperty("hits")] public List<ModrinthProject> Hits { get; set; }
        [JsonProperty("offset")] public int Offset { get; set; }
        [JsonProperty("limit")] public int Limit { get; set; }
        [JsonProperty("total_hits")] public long TotalHits { get; set; }
    }

    /// <summary>项目详情（详情页展示用，包含完整简介与图片）。</summary>
    public class ModrinthProjectDetail
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("slug")] public string Slug { get; set; }
        [JsonProperty("project_type")] public string ProjectType { get; set; }
        [JsonProperty("title")] public string Title { get; set; }
        [JsonProperty("description")] public string Description { get; set; }
        [JsonProperty("body")] public string Body { get; set; }
        [JsonProperty("icon_url")] public string IconUrl { get; set; }
        [JsonProperty("gallery")] public List<ModrinthGalleryImage> Gallery { get; set; }
        [JsonProperty("categories")] public List<string> Categories { get; set; }
        [JsonProperty("additional_categories")] public List<string> AdditionalCategories { get; set; }
        [JsonProperty("game_versions")] public List<string> GameVersions { get; set; }
        [JsonProperty("loaders")] public List<string> Loaders { get; set; }
        [JsonProperty("versions")] public List<string> VersionIds { get; set; }
        [JsonProperty("downloads")] public long Downloads { get; set; }
        [JsonProperty("followers")] public long Followers { get; set; }
        [JsonProperty("client_side")] public string ClientSide { get; set; }
        [JsonProperty("server_side")] public string ServerSide { get; set; }
        [JsonProperty("license")] public ModrinthLicense License { get; set; }
        [JsonProperty("published")] public string Published { get; set; }
        [JsonProperty("updated")] public string Updated { get; set; }
        [JsonProperty("source_url")] public string SourceUrl { get; set; }
        [JsonProperty("issues_url")] public string IssuesUrl { get; set; }
        [JsonProperty("wiki_url")] public string WikiUrl { get; set; }
        [JsonProperty("discord_url")] public string DiscordUrl { get; set; }
        [JsonProperty("donation_urls")] public List<ModrinthDonationUrl> DonationUrls { get; set; }
        [JsonProperty("color")] public int? Color { get; set; }
        [JsonProperty("status")] public string Status { get; set; }
    }

    public class ModrinthVersion
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("project_id")] public string ProjectId { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("version_number")] public string VersionNumber { get; set; }
        [JsonProperty("version_type")] public string VersionType { get; set; }
        [JsonProperty("changelog")] public string Changelog { get; set; }
        [JsonProperty("date_published")] public string DatePublished { get; set; }
        [JsonProperty("downloads")] public long Downloads { get; set; }
        [JsonProperty("game_versions")] public List<string> GameVersions { get; set; }
        [JsonProperty("loaders")] public List<string> Loaders { get; set; }
        [JsonProperty("files")] public List<ModrinthFile> Files { get; set; }
        [JsonProperty("dependencies")] public List<ModrinthDependency> Dependencies { get; set; }
        [JsonProperty("featured")] public bool Featured { get; set; }

        public string LoadersText => LoaderNames.Join(Loaders);
        public string VersionRangeShort => VersionRanges.Format(GameVersions);
        public string PublishedText => VersionRanges.FormatDate(DatePublished);
    }

    public class ModrinthFile
    {
        [JsonProperty("hashes")] public Dictionary<string, string> Hashes { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
        [JsonProperty("filename")] public string Filename { get; set; }
        [JsonProperty("primary")] public bool Primary { get; set; }
        [JsonProperty("size")] public long Size { get; set; }
    }

    public class ModrinthDependency
    {
        [JsonProperty("version_id")] public string VersionId { get; set; }
        [JsonProperty("project_id")] public string ProjectId { get; set; }
        [JsonProperty("file_name")] public string FileName { get; set; }
        [JsonProperty("dependency_type")] public string DependencyType { get; set; }
    }

    /// <summary>项目详情 + 版本列表的组合结果，前端一次请求即可拿到全部展示数据。</summary>
    public class ModrinthProjectInfo
    {
        public string Id { get; set; }
        public string Slug { get; set; }
        public string Title { get; set; }
        public string ProjectType { get; set; }
        public string Description { get; set; }
        public string Body { get; set; }
        public string IconUrl { get; set; }
        public List<string> Gallery { get; set; } = new List<string>();
        public List<string> Loaders { get; set; } = new List<string>();
        public List<string> LoadersRaw { get; set; } = new List<string>();
        public List<string> GameVersions { get; set; } = new List<string>();
        public string VersionRange { get; set; }
        public string VersionRangeFamily { get; set; }
        public string PublishedText { get; set; }
        public string UpdatedText { get; set; }
        public string Published { get; set; }
        public long Downloads { get; set; }
        public long Followers { get; set; }
        public string ClientSide { get; set; }
        public string ServerSide { get; set; }
        public string License { get; set; }
        public List<string> Categories { get; set; } = new List<string>();
        public List<ModrinthVersion> Versions { get; set; } = new List<ModrinthVersion>();
        public string SourceUrl { get; set; }
        public string IssuesUrl { get; set; }
        public string WikiUrl { get; set; }
        public string DiscordUrl { get; set; }

        public string LoadersText => LoaderNames.Join(LoadersRaw);

        public string ToText()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Title + "  [" + ProjectType + "]");
            var shown = GameVersions.Count > 16
                ? string.Join(", ", GameVersions.Take(16)) + ", …共 " + GameVersions.Count + " 个"
                : string.Join(", ", GameVersions);
            sb.AppendLine("简介: " + Description);
            sb.AppendLine("支持版本: " + VersionRange + "   (" + shown + ")");
            sb.AppendLine("加载器: " + (LoadersRaw.Count > 0 ? LoadersText : "无（通用）"));
            sb.AppendLine("图片: " + (IconUrl ?? "(无图标)"));
            foreach (var g in Gallery.Take(6)) sb.AppendLine("      " + g);
            sb.AppendLine("发布日期: " + PublishedText + "   更新: " + UpdatedText);
            sb.AppendLine("下载量: " + Downloads + "   关注: " + Followers);
            if (!string.IsNullOrEmpty(License)) sb.AppendLine("协议: " + License);
            if (!string.IsNullOrEmpty(SourceUrl)) sb.AppendLine("源码: " + SourceUrl);
            if (!string.IsNullOrEmpty(WikiUrl)) sb.AppendLine("Wiki: " + WikiUrl);
            if (Versions.Count > 0)
            {
                sb.AppendLine("可用版本 (" + Versions.Count + "):");
                foreach (var v in Versions.Take(10))
                    sb.AppendLine("  " + v.VersionNumber + "  " + v.VersionRangeShort + "  " + v.LoadersText + "  " + v.PublishedText);
            }
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>加载器名称规范化与展示（optifine/iris/quilt/neoforge/forge/fabric 等）。</summary>
    public static class LoaderNames
    {
        public static readonly string[] Supported =
        {
            "fabric", "forge", "neoforge", "quilt", "iris", "optifine", "liteloader", "rift", "canvas", "datapack", "vanilla", "minecraft"
        };

        /// <summary>把用户输入（大小写/别名）规范化为 Modrinth 使用的类别名。</summary>
        public static string Normalize(string name)
        {
            var n = (name ?? "").Trim().ToLowerInvariant();
            switch (n)
            {
                case "optifine": case "opti": return "optifine";
                case "iris": case "iris-shader": case "iris-shaders": return "iris";
                case "quilt": return "quilt";
                case "neoforge": case "neo": return "neoforge";
                case "forge": return "forge";
                case "fabric": return "fabric";
                case "vanilla": case "原版": return "vanilla";
                case "liteloader": return "liteloader";
                case "rift": return "rift";
                case "canvas": return "canvas";
                case "datapack": return "datapack";
                default: return n;
            }
        }

        public static string Display(string name)
        {
            switch (Normalize(name))
            {
                case "fabric": return "Fabric";
                case "forge": return "Forge";
                case "neoforge": return "NeoForge";
                case "quilt": return "Quilt";
                case "iris": return "Iris";
                case "optifine": return "OptiFine";
                case "liteloader": return "LiteLoader";
                case "rift": return "Rift";
                case "canvas": return "Canvas";
                case "datapack": return "数据包";
                case "vanilla": return "原版";
                case "minecraft": return "通用";
                default: return name;
            }
        }

        public static string Join(IEnumerable<string> loaders)
        {
            if (loaders == null) return "";
            return string.Join(" / ", loaders.Where(l => !string.IsNullOrWhiteSpace(l)).Select(Display).Distinct());
        }

        /// <summary>只保留真正的加载器名（过滤 optimization/cursed/utility 等普通分类）。</summary>
        public static string JoinLoaders(IEnumerable<string> items)
        {
            if (items == null) return "";
            var known = items.Select(Normalize).Where(n => Supported.Contains(n)).ToList();
            return string.Join(" / ", known.Select(Display).Distinct());
        }
    }

    /// <summary>版本列表 → 可读范围（1.20.1-1.21.4 / 1.20.1+ / 1.20.x）。</summary>
    public static class VersionRanges
    {
        private static int[] Parse(string version)
        {
            if (string.IsNullOrEmpty(version)) return new[] { -1 };
            var main = version.Split('-')[0];
            var parts = main.Split('.');
            var list = new List<int>();
            foreach (var p in parts)
            {
                int n;
                if (!int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) break;
                list.Add(n);
            }
            return list.Count == 0 ? new[] { -1 } : list.ToArray();
        }

        public static int Compare(string a, string b)
        {
            var pa = Parse(a);
            var pb = Parse(b);
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                var va = i < pa.Length ? pa[i] : 0;
                var vb = i < pb.Length ? pb[i] : 0;
                if (va != vb) return va < vb ? -1 : 1;
            }
            return 0;
        }

        private static string Family(string version)
        {
            var p = Parse(version);
            if (p.Length >= 2) return p[0] + "." + p[1];
            if (p.Length == 1) return p[0].ToString();
            return version;
        }

        /// <summary>
        /// 生成范围文本：
        /// 单版本 → 1.21.4；同系列多补丁 → 1.20.x；
        /// 支持到最新正式版 → 1.20.1+；否则 → 1.20.1-1.21.4。
        /// </summary>
        public static string Format(IEnumerable<string> versions, IEnumerable<string> knownReleasesNewestFirst = null)
        {
            var raw = versions == null
                ? new List<string>()
                : versions.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList();
            if (raw.Count == 0) return "";

            var list = raw.Where(IsReleaseLike).ToList();
            if (list.Count == 0) list = raw;
            list.Sort((a, b) => Compare(a, b));
            if (list.Count == 1) return Base(list[0]);

            var min = Base(list[0]);
            var max = Base(list[list.Count - 1]);

            if (list.All(v => Family(v) == Family(list[0]))
                && list.Count > 1)
                return Family(list[0]) + ".x";

            if (knownReleasesNewestFirst != null)
            {
                var known = knownReleasesNewestFirst.ToList();
                if (known.Count > 0 && Compare(max, known[0]) >= 0 && ContainsContiguous(known, list))
                    return min + "+";
            }

            return min + "-" + max;
        }

        private static bool IsReleaseLike(string v)
        {
            return v != null && System.Text.RegularExpressions.Regex.IsMatch(v, @"^[0-9]+(\.[0-9]+)+$");
        }

        /// <summary>去掉 -pre1/-rc-2 等后缀，仅用于展示端点。</summary>
        private static string Base(string v)
        {
            if (string.IsNullOrEmpty(v)) return v;
            var idx = v.IndexOf('-');
            return idx > 0 ? v.Substring(0, idx) : v;
        }

        /// <summary>列表中的版本是否在已知正式版序列中连续排列（且覆盖到最新版）。</summary>
        private static bool ContainsContiguous(List<string> known, List<string> list)
        {
            var start = known.FindIndex(v => string.Equals(Base(v), Base(list[list.Count - 1]), StringComparison.OrdinalIgnoreCase));
            if (start < 0 || start - (list.Count - 1) < 0) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (!string.Equals(Base(known[start - i]), Base(list[list.Count - 1 - i]), StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        /// <summary>系列范围，例如 1.20.x-1.21.x（适合紧凑展示）。</summary>
        public static string FormatFamily(IEnumerable<string> versions)
        {
            var raw = versions == null
                ? new List<string>()
                : versions.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList();
            if (raw.Count == 0) return "";
            var list = raw.Where(IsReleaseLike).ToList();
            if (list.Count == 0) list = raw;
            list.Sort((a, b) => Compare(a, b));
            var minF = Family(list[0]);
            var maxF = Family(list[list.Count - 1]);
            return minF == maxF ? minF + ".x" : minF + ".x-" + maxF + ".x";
        }

        public static string FormatDate(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return "";
            DateTime dt;
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
                return dt.ToLocalTime().ToString("yyyy-MM-dd");
            return iso.Length >= 10 ? iso.Substring(0, 10) : iso;
        }
    }

    /// <summary>Modrinth API 客户端（无需 API Key），用于搜索与下载模组/光影/材质/整合包。</summary>
    public class ModrinthClient
    {
        private const string ApiBase = "https://api.modrinth.com/v2";
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;
        private readonly object _tagLock = new object();
        private List<string> _releaseVersions;

        public ModrinthClient(LauncherOptions options, Downloader downloader)
        {
            _options = options;
            _downloader = downloader;
        }

        /// <summary>搜索（projectType: mod/shader/resourcepack/modpack/datapack）。</summary>
        public async Task<List<ModrinthProject>> SearchAsync(string query, string projectType, string loader,
            string gameVersion, int limit = 20, CancellationToken ct = default(CancellationToken))
        {
            return await SearchAsync(query, projectType,
                string.IsNullOrEmpty(loader) ? null : new[] { loader },
                string.IsNullOrEmpty(gameVersion) ? null : new[] { gameVersion },
                null, 0, limit, ct).ConfigureAwait(false);
        }

        /// <summary>搜索（支持多加载器、多版本、排序与分页）。</summary>
        public async Task<List<ModrinthProject>> SearchAsync(string query, string projectType,
            IEnumerable<string> loaders, IEnumerable<string> gameVersions, string sortBy,
            int offset, int limit, CancellationToken ct = default(CancellationToken))
        {
            var groups = new List<string>();
            if (!string.IsNullOrEmpty(projectType)) groups.Add("[\"project_type:" + projectType + "\"]");

            var loaderList = loaders?.Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(LoaderNames.Normalize).Distinct().ToList();
            if (loaderList != null && loaderList.Count > 0)
                groups.Add("[" + string.Join(",", loaderList.Select(l => "\"categories:" + l + "\"")) + "]");

            var versionList = gameVersions?.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList();
            if (versionList != null && versionList.Count > 0)
                groups.Add("[" + string.Join(",", versionList.Select(v => "\"versions:" + v + "\"")) + "]");

            var url = ApiBase + "/search?query=" + Uri.EscapeDataString(query ?? "") +
                      "&limit=" + Math.Max(1, Math.Min(limit, 100)) +
                      "&offset=" + Math.Max(0, offset) +
                      (sortBy != null ? "&index=" + Uri.EscapeDataString(sortBy) : "") +
                      (groups.Count > 0 ? "&facets=" + Uri.EscapeDataString("[" + string.Join(",", groups) + "]") : "");

            var json = await _downloader.GetStringAsync(url, ct).ConfigureAwait(false);
            var result = JsonConvert.DeserializeObject<ModrinthSearchResult>(json);
            var hits = result?.Hits ?? new List<ModrinthProject>();

            var releases = await GetReleaseVersionsAsync(ct).ConfigureAwait(false);
            foreach (var h in hits)
            {
                h.Loaders = LoaderNames.JoinLoaders(h.DisplayCategories ?? h.Categories);
                h.VersionRange = VersionRanges.Format(h.Versions, releases);
                h.VersionRangeFamily = VersionRanges.FormatFamily(h.Versions);
            }

            if (hits.Any(h => string.IsNullOrEmpty(h.Loaders)))
                await FillLoadersAsync(hits, ct).ConfigureAwait(false);

            return hits;
        }

        /// <summary>搜索结果里的整合包/材质包没有加载器分类，用批量接口补齐。</summary>
        private async Task FillLoadersAsync(List<ModrinthProject> hits, CancellationToken ct)
        {
            try
            {
                var ids = hits.Where(h => string.IsNullOrEmpty(h.Loaders) && !string.IsNullOrEmpty(h.ProjectId))
                              .Select(h => h.ProjectId).Take(100).ToList();
                if (ids.Count == 0) return;

                var json = await _downloader.GetStringAsync(
                    ApiBase + "/projects?ids=" + Uri.EscapeDataString(JsonConvert.SerializeObject(ids)), ct).ConfigureAwait(false);
                var projects = JsonConvert.DeserializeObject<List<ModrinthProjectDetail>>(json);
                if (projects == null) return;

                var map = projects.ToDictionary(x => x.Id, x => x);
                foreach (var h in hits)
                {
                    ModrinthProjectDetail d;
                    if (string.IsNullOrEmpty(h.Loaders) && map.TryGetValue(h.ProjectId, out d))
                        h.Loaders = LoaderNames.Join(d.Loaders);
                }
            }
            catch
            {
            }
        }

        /// <summary>项目详情（完整简介、图片、发布日期、支持版本与加载器）。</summary>
        public async Task<ModrinthProjectDetail> GetProjectAsync(string idOrSlug, CancellationToken ct = default(CancellationToken))
        {
            var json = await _downloader.GetStringAsync(ApiBase + "/project/" + Uri.EscapeDataString(idOrSlug), ct).ConfigureAwait(false);
            return JsonConvert.DeserializeObject<ModrinthProjectDetail>(json);
        }

        /// <summary>项目详情 + 版本列表（前端详情页一次调用即可）。</summary>
        public async Task<ModrinthProjectInfo> GetProjectInfoAsync(string idOrSlug, string loader = null,
            string gameVersion = null, CancellationToken ct = default(CancellationToken))
        {
            var project = await GetProjectAsync(idOrSlug, ct).ConfigureAwait(false);
            if (project == null) throw new InvalidOperationException("项目不存在: " + idOrSlug);

            var versions = await GetVersionsAsync(idOrSlug, loader, gameVersion, ct).ConfigureAwait(false);
            var releases = await GetReleaseVersionsAsync(ct).ConfigureAwait(false);
            var gameVersions = project.GameVersions ?? new List<string>();

            return new ModrinthProjectInfo
            {
                Id = project.Id,
                Slug = project.Slug,
                Title = project.Title,
                ProjectType = project.ProjectType,
                Description = project.Description,
                Body = project.Body,
                IconUrl = project.IconUrl,
                Gallery = project.Gallery?.Select(g => g.Url).Where(u => !string.IsNullOrEmpty(u)).ToList() ?? new List<string>(),
                Loaders = project.Loaders?.Select(LoaderNames.Display).ToList() ?? new List<string>(),
                LoadersRaw = project.Loaders ?? new List<string>(),
                GameVersions = gameVersions,
                VersionRange = VersionRanges.Format(gameVersions, releases),
                VersionRangeFamily = VersionRanges.FormatFamily(gameVersions),
                Published = project.Published,
                PublishedText = VersionRanges.FormatDate(project.Published),
                UpdatedText = VersionRanges.FormatDate(project.Updated),
                Downloads = project.Downloads,
                Followers = project.Followers,
                ClientSide = project.ClientSide,
                ServerSide = project.ServerSide,
                License = project.License?.Name,
                Categories = (project.Categories ?? new List<string>())
                    .Concat(project.AdditionalCategories ?? new List<string>()).Distinct().ToList(),
                Versions = versions,
                SourceUrl = project.SourceUrl,
                IssuesUrl = project.IssuesUrl,
                WikiUrl = project.WikiUrl,
                DiscordUrl = project.DiscordUrl
            };
        }

        public async Task<List<ModrinthVersion>> GetVersionsAsync(string projectIdOrSlug, string loader,
            string gameVersion, CancellationToken ct = default(CancellationToken))
        {
            var filters = new List<string>();
            if (!string.IsNullOrEmpty(loader)) filters.Add("loaders=" + Uri.EscapeDataString("[\"" + LoaderNames.Normalize(loader) + "\"]"));
            if (!string.IsNullOrEmpty(gameVersion)) filters.Add("game_versions=" + Uri.EscapeDataString("[\"" + gameVersion + "\"]"));
            var url = ApiBase + "/project/" + Uri.EscapeDataString(projectIdOrSlug) + "/version" +
                      (filters.Count > 0 ? "?" + string.Join("&", filters) : "");
            var json = await _downloader.GetStringAsync(url, ct).ConfigureAwait(false);
            return JsonConvert.DeserializeObject<List<ModrinthVersion>>(json) ?? new List<ModrinthVersion>();
        }

        public async Task<ModrinthVersion> GetVersionAsync(string versionId, CancellationToken ct = default(CancellationToken))
        {
            var json = await _downloader.GetStringAsync(ApiBase + "/version/" + Uri.EscapeDataString(versionId), ct).ConfigureAwait(false);
            return JsonConvert.DeserializeObject<ModrinthVersion>(json);
        }

        /// <summary>最新正式版游戏版本列表（用于判断 x.x.x+ 形式），带缓存。</summary>
        public async Task<List<string>> GetReleaseVersionsAsync(CancellationToken ct = default(CancellationToken))
        {
            lock (_tagLock) if (_releaseVersions != null) return _releaseVersions;
            try
            {
                var json = await _downloader.GetStringAsync(ApiBase + "/tag/game_version", ct).ConfigureAwait(false);
                var tags = JsonConvert.DeserializeObject<List<GameVersionTag>>(json) ?? new List<GameVersionTag>();
                var releases = tags.Where(t => t.VersionType == "release")
                    .Select(t => t.Version).Distinct().ToList();
                releases.Sort((a, b) => VersionRanges.Compare(b, a));
                lock (_tagLock) _releaseVersions = releases;
                return releases;
            }
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>把项目的首选文件下载到对应目录（mods/shaderpacks/resourcepacks/modpacks...）。</summary>
        public async Task<string> InstallAsync(string projectIdOrSlug, string loader, string gameVersion, string versionId, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            var versions = await GetVersionsAsync(projectIdOrSlug, loader, gameVersion, ct).ConfigureAwait(false);
            var version = versions.FirstOrDefault(v => v.Id == versionId || v.VersionNumber == versionId)
                          ?? versions.FirstOrDefault(v => v.VersionType == "release")
                          ?? versions.FirstOrDefault();
            if (version == null) throw new InvalidOperationException("未找到可用版本: " + projectIdOrSlug);

            progress?.Report($"选中版本 {version.Name} ({version.VersionNumber}) 支持 {version.VersionRangeShort} 加载器: {version.LoadersText}");

            var project = await GetProjectAsync(projectIdOrSlug, ct).ConfigureAwait(false);
            var targetDir = MapProjectType(project?.ProjectType);
            Util.EnsureDirectory(targetDir);

            var primary = version.Files.FirstOrDefault(f => f.Primary) ?? version.Files.FirstOrDefault();
            if (primary == null) throw new InvalidOperationException("该版本没有可下载文件");

            var dest = Path.Combine(targetDir, Util.SafeFileName(primary.Filename));
            progress?.Report("下载 " + primary.Filename);
            await _downloader.DownloadAsync(primary.Url, dest, primary.Hashes?.ContainsKey("sha1") == true ? primary.Hashes["sha1"] : null, ct).ConfigureAwait(false);
            return dest;
        }

        /// <summary>下载指定版本的某个文件（按文件名后缀筛选，例如 .mrpack/.jar）。</summary>
        public async Task<string> InstallVersionAsync(string projectIdOrSlug, string versionId, string extension,
            IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            var version = await GetVersionAsync(versionId, ct).ConfigureAwait(false);
            if (version == null) throw new InvalidOperationException("版本不存在: " + versionId);

            var project = await GetProjectAsync(projectIdOrSlug, ct).ConfigureAwait(false);
            var targetDir = MapProjectType(project?.ProjectType);
            Util.EnsureDirectory(targetDir);

            var file = extension == null
                ? version.Files.FirstOrDefault(f => f.Primary) ?? version.Files.FirstOrDefault()
                : version.Files.FirstOrDefault(f => (f.Filename ?? "").EndsWith(extension, StringComparison.OrdinalIgnoreCase));
            if (file == null) throw new InvalidOperationException("该版本没有 " + extension + " 文件");

            var dest = Path.Combine(targetDir, Util.SafeFileName(file.Filename));
            progress?.Report("下载 " + file.Filename);
            await _downloader.DownloadAsync(file.Url, dest, file.Hashes?.ContainsKey("sha1") == true ? file.Hashes["sha1"] : null, ct).ConfigureAwait(false);
            return dest;
        }

        private string MapProjectType(string projectType)
        {
            switch (projectType)
            {
                case "shader": return _options.ShaderpacksDir;
                case "resourcepack": return _options.ResourcepacksDir;
                case "modpack": return _options.ModpacksDir;
                case "datapack": return Path.Combine(_options.MinecraftDirectory, "datapacks");
                case "mod":
                default: return _options.ModsDir;
            }
        }

        private class GameVersionTag
        {
            [JsonProperty("version")] public string Version { get; set; }
            [JsonProperty("version_type")] public string VersionType { get; set; }
            [JsonProperty("date")] public string Date { get; set; }
            [JsonProperty("major")] public bool Major { get; set; }
        }
    }
}