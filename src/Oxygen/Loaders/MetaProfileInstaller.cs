using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Oxygen.Loaders
{
    /// <summary>Fabric / Quilt 这类提供 meta profile JSON 的加载器通用安装器。</summary>
    public class MetaProfileInstaller
    {
        private readonly string _name;
        private readonly string _baseUrl;   // 例如 https://meta.fabricmc.net/v2
        private readonly string _versionsPath; // 例如 /versions/loader/{mc}
        private readonly string _profilePath;  // 例如 /versions/loader/{mc}/{loader}/profile/json
        private readonly LauncherOptions _options;
        private readonly Downloader _downloader;

        public MetaProfileInstaller(string name, string baseUrl, string versionsPath, string profilePath,
            LauncherOptions options, Downloader downloader)
        {
            _name = name;
            _baseUrl = baseUrl;
            _versionsPath = versionsPath;
            _profilePath = profilePath;
            _options = options;
            _downloader = downloader;
        }

        public async Task<List<string>> GetLoaderVersionsAsync(string mcVersion, CancellationToken ct = default(CancellationToken))
        {
            var url = _baseUrl + _versionsPath.Replace("{mc}", Uri.EscapeDataString(mcVersion));
            var json = await _downloader.GetStringAsync(url, ct).ConfigureAwait(false);
            var arr = JArray.Parse(json);
            var result = new List<string>();
            foreach (var item in arr)
            {
                var v = item["loader"]?["version"]?.Value<string>();
                if (!string.IsNullOrEmpty(v)) result.Add(v);
            }
            return result;
        }

        public async Task<string> GetLatestLoaderVersionAsync(string mcVersion, CancellationToken ct = default(CancellationToken))
        {
            var versions = await GetLoaderVersionsAsync(mcVersion, ct).ConfigureAwait(false);
            var stable = versions.FirstOrDefault(v => !v.Contains("-"));
            return stable ?? versions.FirstOrDefault();
        }

        /// <summary>下载 profile 并保存为版本 JSON，返回版本 id。</summary>
        public async Task<string> InstallAsync(string mcVersion, string loaderVersion, IProgress<string> progress, CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrEmpty(loaderVersion))
                loaderVersion = await GetLatestLoaderVersionAsync(mcVersion, ct).ConfigureAwait(false);

            progress?.Report($"{_name}: 获取 {mcVersion} / {loaderVersion} 的 profile");
            var url = _baseUrl + _profilePath.Replace("{mc}", Uri.EscapeDataString(mcVersion))
                .Replace("{loader}", Uri.EscapeDataString(loaderVersion));
            var json = await _downloader.GetStringAsync(url, ct).ConfigureAwait(false);

            var profile = JObject.Parse(json);
            var id = profile["id"]?.Value<string>() ?? $"{_name.ToLowerInvariant()}-loader-{loaderVersion}-{mcVersion}";

            var dir = _options.VersionDir(id);
            Util.EnsureDirectory(dir);
            File.WriteAllText(Path.Combine(dir, id + ".json"), json);

            progress?.Report($"{_name}: 已写入版本 {id}");
            return id;
        }
    }
}