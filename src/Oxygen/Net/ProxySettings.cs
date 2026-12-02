using System;
using System.Net;
using System.Net.Http;

namespace Oxygen
{
    /// <summary>
    /// 网络代理设置。支持三种模式：
    /// system（读取系统/WinINET/环境变量代理）、none（直连）、custom（显式 http 代理）。
    /// 所有 HttpClient（下载器与认证）都由本类创建，保证全局一致。
    /// </summary>
    public class ProxySettings
    {
        /// <summary>代理模式：system | none | custom。</summary>
        public string Mode { get; set; } = "system";

        /// <summary>自定义代理地址，如 http://127.0.0.1:7890 或 socks5://127.0.0.1:1080（socks 需 .NET 支持）。</summary>
        public string Url { get; set; }

        /// <summary>自定义代理用户名（可选）。</summary>
        public string Username { get; set; }

        /// <summary>自定义代理密码（可选）。</summary>
        public string Password { get; set; }

        /// <summary>是否对本机地址绕过代理。</summary>
        public bool BypassLocal { get; set; } = true;

        /// <summary>绕过代理的地址列表，分号或逗号分隔。</summary>
        public string BypassList { get; set; }

        /// <summary>调用方是否显式指定了代理（供配置文件加载时判断优先级）。</summary>
        public bool Specified { get; private set; }

        public bool Enabled
        {
            get
            {
                var m = (Mode ?? "system").Trim().ToLowerInvariant();
                if (m == "none" || m == "off" || m == "direct" || m == "false") return false;
                if (m == "custom") return !string.IsNullOrWhiteSpace(Url);
                return true;
            }
        }

        public static ProxySettings System()
        {
            return new ProxySettings { Mode = "system", Specified = true };
        }

        public static ProxySettings None()
        {
            return new ProxySettings { Mode = "none", Specified = true };
        }

        public static ProxySettings Custom(string url)
        {
            return new ProxySettings { Mode = "custom", Url = url, Specified = true };
        }

        /// <summary>标记为显式指定（配置文件覆盖时跳过）。</summary>
        public void MarkSpecified()
        {
            Specified = true;
        }

        /// <summary>按当前设置构造 IWebProxy；返回 null 表示直连。</summary>
        public IWebProxy CreateWebProxy()
        {
            var mode = (Mode ?? "system").Trim().ToLowerInvariant();
            if (mode == "none" || mode == "off" || mode == "direct" || mode == "false") return null;

            if (mode == "custom")
            {
                if (string.IsNullOrWhiteSpace(Url)) return null;
                var proxy = new WebProxy(Url.Trim());
                if (!string.IsNullOrEmpty(Username))
                    proxy.Credentials = new NetworkCredential(Username, Password);
                if (!string.IsNullOrEmpty(BypassList))
                    proxy.BypassList = BypassList.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (BypassLocal) proxy.BypassProxyOnLocal = true;
                return proxy;
            }

            // system：读取系统代理（WinINET / 环境变量 HTTP_PROXY、HTTPS_PROXY、ALL_PROXY）
            try
            {
                var env = EnvironmentProxy();
                if (env != null) return env;
                return WebRequest.GetSystemWebProxy();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>从环境变量读取代理（优先级：HTTPS_PROXY / ALL_PROXY / HTTP_PROXY）。</summary>
        private static IWebProxy EnvironmentProxy()
        {
            var raw = Environment.GetEnvironmentVariable("HTTPS_PROXY")
                      ?? Environment.GetEnvironmentVariable("https_proxy")
                      ?? Environment.GetEnvironmentVariable("ALL_PROXY")
                      ?? Environment.GetEnvironmentVariable("all_proxy")
                      ?? Environment.GetEnvironmentVariable("HTTP_PROXY")
                      ?? Environment.GetEnvironmentVariable("http_proxy");
            if (string.IsNullOrWhiteSpace(raw)) return null;
            try { return new WebProxy(raw.Trim()); } catch { return null; }
        }

        /// <summary>创建统一的 HttpClientHandler（含解压、重定向、代理与连接上限）。</summary>
        public HttpClientHandler CreateHandler(int maxConnectionsPerServer = 32)
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = true,
                MaxConnectionsPerServer = Math.Max(1, maxConnectionsPerServer)
            };

            var proxy = CreateWebProxy();
            if (proxy != null)
            {
                handler.UseProxy = true;
                handler.Proxy = proxy;
            }
            else
            {
                handler.UseProxy = false;
            }
            return handler;
        }

        /// <summary>探测当前系统实际使用的代理地址，供前端展示（无代理时返回 null）。</summary>
        public static string DetectSystemProxy()
        {
            try
            {
                var env = EnvironmentProxy();
                if (env is WebProxy)
                {
                    var wp = (WebProxy)env;
                    if (wp.Address != null) return wp.Address.ToString();
                }

                var p = WebRequest.GetSystemWebProxy();
                if (p == null) return null;
                var testUri = new Uri("https://launchermeta.mojang.com/");
                var resolved = p.GetProxy(testUri);
                if (resolved == null || resolved == testUri) return null;
                return resolved.ToString();
            }
            catch
            {
                return null;
            }
        }

        public string ToText()
        {
            var mode = (Mode ?? "system").Trim().ToLowerInvariant();
            if (mode == "none") return "直连（不使用代理）";
            if (mode == "custom") return "自定义代理: " + (string.IsNullOrEmpty(Url) ? "(未填写)" : Url);
            var detected = DetectSystemProxy();
            return detected == null ? "系统代理（当前未检测到代理）" : "系统代理: " + detected;
        }
    }
}