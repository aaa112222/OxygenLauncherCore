using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Oxygen.Authentication
{
    /// <summary>远程连接登录的起始信息，直接交给前端展示即可。</summary>
    public class RemoteConnectSession
    {
        /// <summary>微软官方「远程连接」页：https://aka.ms/remoteconnect</summary>
        public string LandingUri { get; set; }

        /// <summary>需要用户实际打开的授权地址（登录完成后地址栏会带 code）。</summary>
        public string AuthorizeUri { get; set; }

        /// <summary>是否已自动拉起系统浏览器。</summary>
        public bool BrowserOpened { get; set; }

        public string ToText()
        {
            return "方式一：打开 " + LandingUri + " 登录微软账号；" +
                   "方式二：直接打开 " + AuthorizeUri + " ，登录后把浏览器地址栏的完整地址复制回来。";
        }
    }

    /// <summary>
    /// 第二种登录方式：浏览器授权 + 回填回调地址（远程连接 / aka.ms/remoteconnect）。
    /// 与设备码流程的区别：不需要轮询、不需要程序等待，用户在浏览器登录完成后把地址栏内容粘回来即可。
    /// 同样只使用公开的 client_id，不涉及任何 client_secret，也不硬编码任何凭据。
    /// </summary>
    public static class RemoteConnectLogin
    {
        public const string LandingUri = "https://aka.ms/remoteconnect";

        private const string AuthorizeUrl = "https://login.live.com/oauth20_authorize.srf";
        private const string TokenUrl = "https://login.live.com/oauth20_token.srf";
        private const string RedirectUri = "https://login.live.com/oauth20_desktop.srf";
        private const string Scope = "XboxLive.signin offline_access";

        /// <summary>构造授权地址，并尝试拉起系统浏览器。</summary>
        public static RemoteConnectSession Start(string clientId, bool openBrowser = true)
        {
            if (string.IsNullOrWhiteSpace(clientId))
                throw new AuthException("missing_client_id",
                    "未配置 authClientId。请在 <mc>/Oxygen/config.json 填写你自己的 Azure 应用 client_id（公开标识，不是密码），详见 README「登录」章节。");

            var session = new RemoteConnectSession
            {
                LandingUri = LandingUri,
                AuthorizeUri = BuildAuthorizeUrl(clientId.Trim())
            };
            if (openBrowser) session.BrowserOpened = TryOpenBrowser(session.AuthorizeUri);
            return session;
        }

        public static string BuildAuthorizeUrl(string clientId)
        {
            return AuthorizeUrl
                   + "?client_id=" + Uri.EscapeDataString(clientId)
                   + "&response_type=code"
                   + "&redirect_uri=" + Uri.EscapeDataString(RedirectUri)
                   + "&scope=" + Uri.EscapeDataString(Scope)
                   + "&display=touch"
                   + "&prompt=select_account";
        }

        /// <summary>
        /// 从用户回填的内容里取出授权码：支持完整回调地址、只含 code= 的片段、或裸授权码。
        /// </summary>
        public static string ExtractCode(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                throw new AuthException("empty_code", "请把浏览器地址栏的完整地址（或授权码）粘贴回来");

            var text = input.Trim().Trim('"').Trim();
            var idx = text.IndexOf("code=", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var start = idx + 5;
                var end = text.IndexOfAny(new[] { '&', '#', ' ', '\t', '\r', '\n' }, start);
                var raw = end > start ? text.Substring(start, end - start) : text.Substring(start);
                text = Uri.UnescapeDataString(raw);
            }
            else if (text.IndexOf('=') >= 0)
            {
                throw new AuthException("invalid_code_input",
                    "没有找到 code 参数，请复制登录后浏览器地址栏的完整地址（应包含 code=…）");
            }

            if (string.IsNullOrWhiteSpace(text) || text.Length < 8)
                throw new AuthException("invalid_code_input", "授权码看起来不完整，请重新复制");
            return text;
        }

        /// <summary>用回填内容换取微软令牌，并完成 XBL → XSTS → Minecraft 换票。</summary>
        public static async Task<MinecraftAccount> SignInAsync(string clientId, string codeOrUrl,
            CancellationToken ct = default(CancellationToken))
        {
            var token = await ExchangeCodeAsync(clientId, ExtractCode(codeOrUrl), ct).ConfigureAwait(false);
            var account = await XboxAuth.LoginAsync(token.AccessToken, ct).ConfigureAwait(false);
            account.RefreshToken = token.RefreshToken;
            return account;
        }

        public static async Task<MsTokenResponse> ExchangeCodeAsync(string clientId, string code,
            CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(clientId))
                throw new AuthException("missing_client_id", "未配置 authClientId，无法完成远程连接登录");

            var form = new Dictionary<string, string>
            {
                { "client_id", clientId.Trim() },
                { "grant_type", "authorization_code" },
                { "code", code },
                { "redirect_uri", RedirectUri },
                { "scope", Scope }
            };

            var json = await AuthHttp.PostFormAsync(TokenUrl, form, ct).ConfigureAwait(false);
            var accessToken = (string)json["access_token"];
            if (string.IsNullOrEmpty(accessToken))
                throw new AuthException("invalid_token_response", "微软未返回 access_token，授权码可能已过期，请重新登录");

            var expiresIn = ToInt(json["expires_in"]);
            return new MsTokenResponse
            {
                AccessToken = accessToken,
                RefreshToken = (string)json["refresh_token"],
                ExpiresInSeconds = expiresIn,
                TokenType = (string)json["token_type"],
                Scope = (string)json["scope"],
                ExpiresAtUtc = DateTime.UtcNow.AddSeconds(expiresIn > 0 ? expiresIn : 3600)
            };
        }

        private static int ToInt(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return 0;
            int value;
            return int.TryParse(token.ToString(), out value) ? value : 0;
        }

        private static bool TryOpenBrowser(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}