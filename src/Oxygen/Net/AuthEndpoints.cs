using System;

namespace Oxygen
{
    /// <summary>
    /// 认证接口端点集合。默认全部指向官方地址；设置 RelayBase 后可把请求转发到
    /// 自建/第三方中转服务（用于应对国内访问 login.live.com、xboxlive.com 超时）。
    /// 中转只是地址改写，不涉及任何密钥，也不会把令牌写进程序。
    /// </summary>
    public class AuthEndpoints
    {
        public const string OfficialDeviceCodeUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";
        public const string OfficialTokenUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
        public const string OfficialAuthorizeUrl = "https://login.live.com/oauth20_authorize.srf";
        public const string OfficialLiveTokenUrl = "https://login.live.com/oauth20_token.srf";
        public const string OfficialRedirectUri = "https://login.live.com/oauth20_desktop.srf";
        public const string OfficialXblUrl = "https://user.auth.xboxlive.com/user/authenticate";
        public const string OfficialXstsUrl = "https://xsts.auth.xboxlive.com/xsts/authorize";
        public const string OfficialMcLoginUrl = "https://api.minecraftservices.com/authentication/login_with_xbox";
        public const string OfficialMcProfileUrl = "https://api.minecraftservices.com/minecraft/profile";
        public const string OfficialBedrockAuthUrl = "https://multiplayer.minecraft.net/authentication";

        public string DeviceCodeUrl { get; set; } = OfficialDeviceCodeUrl;
        public string TokenUrl { get; set; } = OfficialTokenUrl;
        public string AuthorizeUrl { get; set; } = OfficialAuthorizeUrl;
        public string LiveTokenUrl { get; set; } = OfficialLiveTokenUrl;
        public string RedirectUri { get; set; } = OfficialRedirectUri;
        public string Scope { get; set; } = "XboxLive.signin offline_access";

        public string XblUrl { get; set; } = OfficialXblUrl;
        public string XstsUrl { get; set; } = OfficialXstsUrl;
        public string McLoginUrl { get; set; } = OfficialMcLoginUrl;
        public string McProfileUrl { get; set; } = OfficialMcProfileUrl;

        /// <summary>Java 版 XSTS 的依赖方标识。</summary>
        public string JavaXstsRelyingParty { get; set; } = "rp://api.minecraftservices.com/";

        /// <summary>基岩版 XSTS 的依赖方标识（与 Java 版不同）。</summary>
        public string BedrockXstsRelyingParty { get; set; } = "http://xboxlive.com";

        /// <summary>基岩版多人游戏认证端点。</summary>
        public string BedrockAuthUrl { get; set; } = OfficialBedrockAuthUrl;

        /// <summary>中转服务地址；为空表示直连官方。</summary>
        public string RelayBase { get; set; }

        /// <summary>中转改写方式：path（默认，{base}/{host}/{path}）或 query（{base}?url={完整地址}）。</summary>
        public string RelayMode { get; set; } = "path";

        public static AuthEndpoints Default()
        {
            return new AuthEndpoints();
        }

        /// <summary>返回设置中转后的副本。</summary>
        public AuthEndpoints WithRelay(string relayBase, string relayMode = "path")
        {
            var copy = Clone();
            copy.RelayBase = string.IsNullOrWhiteSpace(relayBase) ? null : relayBase.Trim();
            if (!string.IsNullOrWhiteSpace(relayMode)) copy.RelayMode = relayMode.Trim().ToLowerInvariant();
            return copy;
        }

        public AuthEndpoints Clone()
        {
            return new AuthEndpoints
            {
                DeviceCodeUrl = DeviceCodeUrl,
                TokenUrl = TokenUrl,
                AuthorizeUrl = AuthorizeUrl,
                LiveTokenUrl = LiveTokenUrl,
                RedirectUri = RedirectUri,
                Scope = Scope,
                XblUrl = XblUrl,
                XstsUrl = XstsUrl,
                McLoginUrl = McLoginUrl,
                McProfileUrl = McProfileUrl,
                JavaXstsRelyingParty = JavaXstsRelyingParty,
                BedrockXstsRelyingParty = BedrockXstsRelyingParty,
                BedrockAuthUrl = BedrockAuthUrl,
                RelayBase = RelayBase,
                RelayMode = RelayMode
            };
        }

        /// <summary>把官方地址改写为实际请求地址（无中转时原样返回）。</summary>
        public string Resolve(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            if (string.IsNullOrEmpty(RelayBase)) return url;

            var baseUrl = RelayBase.TrimEnd('/');
            if ((RelayMode ?? "path") == "query")
                return baseUrl + "?url=" + Uri.EscapeDataString(url);

            var rest = url;
            if (rest.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) rest = rest.Substring(8);
            else if (rest.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) rest = rest.Substring(7);
            return baseUrl + "/" + rest;
        }

        public string ToText()
        {
            return string.IsNullOrEmpty(RelayBase)
                ? "直连官方认证接口"
                : "认证中转: " + RelayBase + "（" + RelayMode + "）";
        }
    }
}