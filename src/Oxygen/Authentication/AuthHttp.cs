using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Oxygen.Authentication
{
    /// <summary>认证流程异常，携带服务端错误码（如 authorization_pending / invalid_grant）。</summary>
    public class AuthException : Exception
    {
        public string ErrorCode { get; }
        public int HttpStatus { get; }

        public AuthException(string errorCode, string message, int httpStatus = 0, Exception inner = null)
            : base(message, inner)
        {
            ErrorCode = errorCode ?? "";
            HttpStatus = httpStatus;
        }
    }

    /// <summary>
    /// 认证专用 HTTP 客户端。与 Downloader 分离：认证请求不走镜像重写，也不带下载器的分块/重试逻辑。
    /// </summary>
    internal static class AuthHttp
    {
        private static readonly HttpClient Client = Create();

        private static HttpClient Create()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = true
            };
            var client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(60);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("OxygenLauncher/1.0.0");
            return client;
        }

        internal static Task<JObject> PostFormAsync(string url, IDictionary<string, string> form, CancellationToken ct)
        {
            return SendAsync(new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(form)
            }, ct);
        }

        internal static Task<JObject> PostJsonAsync(string url, object payload, string bearer, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrEmpty(bearer))
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            return SendAsync(req, ct);
        }

        internal static Task<JObject> GetJsonAsync(string url, string bearer, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(bearer))
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            return SendAsync(req, ct);
        }

        private static async Task<JObject> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            using (req)
            using (var resp = await Client.SendAsync(req, ct).ConfigureAwait(false))
            {
                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                var status = (int)resp.StatusCode;

                JObject json = null;
                try { if (!string.IsNullOrWhiteSpace(body)) json = JObject.Parse(body); }
                catch { /* 非 JSON 响应（如 HTML 错误页） */ }

                if (resp.IsSuccessStatusCode)
                    return json ?? new JObject();

                var code = json != null
                    ? (Str(json["error"]) ?? Str(json["code"]) ?? Str(json["XErr"]) ?? ("http_" + status))
                    : ("http_" + status);
                var desc = json != null
                    ? (Str(json["error_description"]) ?? Str(json["errorMessage"]) ?? Str(json["message"]) ?? body)
                    : body;
                throw new AuthException(code, string.IsNullOrEmpty(desc) ? ("认证请求失败: HTTP " + status) : desc, status);
            }
        }

        private static string Str(JToken token)
        {
            return token == null || token.Type == JTokenType.Null ? null : token.ToString();
        }
    }
}