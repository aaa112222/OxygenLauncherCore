using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Oxygen.Mods
{
    public class CurseForgeMod
    {
        [JsonProperty("id")] public long Id { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("slug")] public string Slug { get; set; }
        [JsonProperty("summary")] public string Summary { get; set; }
        [JsonProperty("downloadCount")] public long DownloadCount { get; set; }
        [JsonProperty("latestFiles")] public List<CurseForgeFile> LatestFiles { get; set; }
    }

    public class CurseForgeFile
    {
        [JsonProperty("id")] public long Id { get; set; }
        [JsonProperty("displayName")] public string DisplayName { get; set; }
        [JsonProperty("fileName")] public string FileName { get; set; }
        [JsonProperty("gameVersions")] public List<string> GameVersions { get; set; }
        [JsonProperty("downloadUrl")] public string DownloadUrl { get; set; }
    }

    public class CurseForgeSearchResponse
    {
        [JsonProperty("data")] public List<CurseForgeMod> Data { get; set; }
    }

    /// <summary>CurseForge API 客户端（搜索需要 API Key；整合包 manifest 的直链下载无需 Key）。</summary>
    public class CurseForgeClient
    {
        private const string ApiBase = "https://api.curseforge.com/v1";
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;
        private readonly string _apiKey;

        public CurseForgeClient(LauncherOptions options, Downloader downloader, string apiKey = null)
        {
            _options = options;
            _downloader = downloader;
            _apiKey = apiKey
                ?? options?.CurseForgeApiKey
                ?? Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY");
        }

        public bool HasApiKey => !string.IsNullOrEmpty(_apiKey);

        public async Task<List<CurseForgeMod>> SearchAsync(string query, string gameVersion, string modLoaderType, int pageSize = 20, CancellationToken ct = default(CancellationToken))
        {
            if (!HasApiKey) throw new InvalidOperationException("CurseForge 搜索需要 API Key（https://console.curseforge.com/）");

            var url = ApiBase + "/mods/search?gameId=432&pageSize=" + pageSize +
                      "&searchFilter=" + Uri.EscapeDataString(query) +
                      (string.IsNullOrEmpty(gameVersion) ? "" : "&gameVersion=" + Uri.EscapeDataString(gameVersion)) +
                      (string.IsNullOrEmpty(modLoaderType) ? "" : "&modLoaderType=" + modLoaderType);

            var headers = new Dictionary<string, string> { ["x-api-key"] = _apiKey };
            var json = await _downloader.GetStringAsync(url, headers, ct).ConfigureAwait(false);
            return JsonConvert.DeserializeObject<CurseForgeSearchResponse>(json)?.Data ?? new List<CurseForgeMod>();
        }

        /// <summary>下载某个 mod 文件到 mods 目录。</summary>
        public async Task<string> InstallAsync(long modId, long fileId, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            var dlUrl = await GetDownloadUrlAsync(modId, fileId, ct).ConfigureAwait(false);
            var fileName = Path.GetFileName(new Uri(dlUrl).AbsolutePath);
            Util.EnsureDirectory(_options.ModsDir);
            var dest = Path.Combine(_options.ModsDir, Util.SafeFileName(fileName));
            progress?.Report("下载 " + fileName);
            await _downloader.DownloadAsync(dlUrl, dest, null, ct).ConfigureAwait(false);
            return dest;
        }

        public async Task<string> GetDownloadUrlAsync(long modId, long fileId, CancellationToken ct = default(CancellationToken))
        {
            if (!HasApiKey) throw new InvalidOperationException("需要 API Key 才能获取下载地址");
            var url = $"{ApiBase}/mods/{modId}/files/{fileId}/download-url";
            var headers = new Dictionary<string, string> { ["x-api-key"] = _apiKey };
            var json = await _downloader.GetStringAsync(url, headers, ct).ConfigureAwait(false);
            var obj = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
            return obj?["data"];
        }
    }
}