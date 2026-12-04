using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Oxygen.Authentication
{
    /// <summary>authlib-injector 注入器信息（外置登录启动所需）。</summary>
    public class AuthlibInjectorInfo
    {
        public string JarPath { get; set; }
        public string Version { get; set; }
        public string DownloadUrl { get; set; }

        /// <summary>本次是否命中本地缓存（未发起下载）。</summary>
        public bool FromCache { get; set; }

        public string ToText()
        {
            return (FromCache ? "已就绪" : "已下载") + " authlib-injector" +
                   (string.IsNullOrEmpty(Version) ? "" : " " + Version) + " → " + JarPath;
        }
    }

    /// <summary>
    /// authlib-injector 自动下载与注入参数构建。
    /// 外置登录（LittleSkin / Blessing Skin 等）必须让 JVM 通过 -javaagent 加载注入器，
    /// 注入器再把认证请求改写为对应 Yggdrasil 服务器。
    /// </summary>
    public static class AuthlibInjector
    {
        /// <summary>官方元数据地址（返回最新版本号与下载地址）。</summary>
        public const string DefaultMetaUrl = "https://authlib-injector.yushi.moe/artifact/latest.json";

        public const string JarFileName = "authlib-injector.jar";
        private const string VersionFileName = "authlib-injector.version";

        /// <summary>注入器 jar 路径（不保证存在）。</summary>
        public static string JarPathFor(LauncherOptions options)
        {
            return Path.Combine(options.AuthlibInjectorDir, JarFileName);
        }

        /// <summary>
        /// 确保注入器已就绪：本地已有则直接复用，否则读取元数据并下载。
        /// force 为 true 时忽略本地缓存强制更新。
        /// </summary>
        public static async Task<AuthlibInjectorInfo> EnsureAsync(LauncherOptions options, Downloader downloader,
            bool force = false, IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (downloader == null) throw new ArgumentNullException(nameof(downloader));

            var jar = JarPathFor(options);
            var versionFile = Path.Combine(options.AuthlibInjectorDir, VersionFileName);
            var localVersion = ReadVersion(versionFile);

            if (!force && File.Exists(jar) && new FileInfo(jar).Length > 0)
            {
                progress?.Report("authlib-injector 已就绪（" + (string.IsNullOrEmpty(localVersion) ? "本地缓存" : localVersion) + "）");
                return new AuthlibInjectorInfo { JarPath = jar, Version = localVersion, FromCache = true };
            }

            var metaUrl = string.IsNullOrWhiteSpace(options.AuthlibInjectorUrl)
                ? DefaultMetaUrl
                : options.AuthlibInjectorUrl.Trim();

            progress?.Report("正在获取 authlib-injector 版本信息 ...");
            var json = await downloader.GetStringAsync(metaUrl, ct).ConfigureAwait(false);
            var meta = JObject.Parse(json);
            var version = (string)meta["version"];
            var downloadUrl = (string)meta["download_url"];
            if (string.IsNullOrWhiteSpace(downloadUrl))
                throw new IOException("authlib-injector 元数据缺少 download_url: " + metaUrl);

            string sha1 = null;
            var checksums = meta["checksums"] as JObject;
            if (checksums != null) sha1 = (string)checksums["sha1"];

            progress?.Report("正在下载 authlib-injector" + (string.IsNullOrEmpty(version) ? "" : " " + version) + " ...");
            await downloader.DownloadAsync(downloadUrl, jar, sha1, ct).ConfigureAwait(false);

            try
            {
                Util.EnsureDirectory(options.AuthlibInjectorDir);
                File.WriteAllText(versionFile, version ?? "", new UTF8Encoding(false));
            }
            catch { }

            progress?.Report("authlib-injector 已下载: " + jar);
            return new AuthlibInjectorInfo { JarPath = jar, Version = version, DownloadUrl = downloadUrl };
        }

        /// <summary>
        /// 预取认证服务器元数据（Base64），用于 -Dauthlibinjector.yggdrasil.prefetched。
        /// 失败返回 null（不预取也能工作，只是启动时多一次网络请求）。
        /// </summary>
        public static async Task<string> FetchPrefetchedAsync(string apiRoot, Downloader downloader,
            CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(apiRoot) || downloader == null) return null;
            try
            {
                var url = apiRoot.TrimEnd('/');
                var json = await downloader.GetStringAsync(url, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(json)) return null;
                return Convert.ToBase64String(new UTF8Encoding(false).GetBytes(json));
            }
            catch
            {
                return null;
            }
        }

        /// <summary>构建 -javaagent 参数（authlib-injector 官方要求 = 后接 API 根地址）。</summary>
        public static string BuildJvmArgument(string jarPath, string apiRoot)
        {
            if (string.IsNullOrWhiteSpace(jarPath)) throw new ArgumentException("缺少 authlib-injector jar 路径", nameof(jarPath));
            if (string.IsNullOrWhiteSpace(apiRoot)) throw new ArgumentException("缺少认证服务器地址", nameof(apiRoot));
            return "-javaagent:" + jarPath + "=" + apiRoot.TrimEnd('/');
        }

        private static string ReadVersion(string versionFile)
        {
            try
            {
                return File.Exists(versionFile) ? File.ReadAllText(versionFile, Encoding.UTF8).Trim() : null;
            }
            catch
            {
                return null;
            }
        }
    }
}