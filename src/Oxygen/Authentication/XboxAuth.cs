using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Oxygen.Authentication
{
    /// <summary>
    /// Xbox Live 换票链：MSA access_token → XBL → XSTS → Minecraft access_token → 玩家档案。
    /// 这一层的输入永远是调用方传入的令牌，本类不保存也不硬编码任何凭据。
    /// </summary>
    public static class XboxAuth
    {
        /// <summary>用微软 access_token 换取一个完整的 Minecraft 账号（官方端点）。</summary>
        public static Task<MinecraftAccount> LoginAsync(string msAccessToken, CancellationToken ct = default(CancellationToken))
        {
            return LoginAsync(msAccessToken, null, ct);
        }

        /// <summary>用微软 access_token 换取一个完整的 Minecraft 账号（可指定认证中转端点）。</summary>
        public static async Task<MinecraftAccount> LoginAsync(string msAccessToken, AuthEndpoints endpoints,
            CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(msAccessToken))
                throw new AuthException("missing_msa_token", "缺少微软访问令牌");

            var ep = endpoints ?? AuthEndpoints.Default();
            var xbl = await AuthenticateXblAsync(msAccessToken, ep, ct).ConfigureAwait(false);
            var xsts = await AuthorizeXstsAsync(xbl.Token, ep, ct).ConfigureAwait(false);
            var mc = await LoginMinecraftAsync(xsts.UserHash, xsts.Token, ep, ct).ConfigureAwait(false);
            var profile = await GetProfileAsync(mc.Token, ep, ct).ConfigureAwait(false);

            return new MinecraftAccount
            {
                Name = profile.Name,
                Uuid = profile.Id,
                AccessToken = mc.Token,
                UserType = "msa",
                Xuid = xsts.Xuid,
                SkinUrl = profile.SkinUrl,
                ExpiresAtUtc = mc.ExpiresAtUtc,
                LoggedInAtUtc = DateTime.UtcNow
            };
        }

        private class XblResult
        {
            public string Token;
            public string UserHash;
        }

        private class XstsResult
        {
            public string Token;
            public string UserHash;
            public string Xuid;
        }

        private class McToken
        {
            public string Token;
            public DateTime ExpiresAtUtc;
        }

        private class McProfile
        {
            public string Id;
            public string Name;
            public string SkinUrl;
        }

        private static async Task<XblResult> AuthenticateXblAsync(string msAccessToken, AuthEndpoints ep, CancellationToken ct)
        {
            var payload = new Dictionary<string, object>
            {
                {
                    "Properties", new Dictionary<string, object>
                    {
                        { "AuthMethod", "RPS" },
                        { "SiteName", "user.auth.xboxlive.com" },
                        { "RpsTicket", "d=" + msAccessToken }
                    }
                },
                { "RelyingParty", "http://auth.xboxlive.com" },
                { "TokenType", "JWT" }
            };

            var json = await AuthHttp.PostJsonAsync(ep.Resolve(ep.XblUrl), payload, null, ct).ConfigureAwait(false);
            var token = (string)json["Token"];
            var uhs = FirstUserHash(json);
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(uhs))
                throw new AuthException("xbl_failed", "Xbox Live 认证失败：未返回 Token/UserHash");
            return new XblResult { Token = token, UserHash = uhs };
        }

        private static async Task<XstsResult> AuthorizeXstsAsync(string xblToken, AuthEndpoints ep, CancellationToken ct)
        {
            var payload = new Dictionary<string, object>
            {
                {
                    "Properties", new Dictionary<string, object>
                    {
                        { "SandboxId", "RETAIL" },
                        { "UserTokens", new[] { xblToken } }
                    }
                },
                { "RelyingParty", ep.JavaXstsRelyingParty },
                { "TokenType", "JWT" }
            };

            JObject json;
            try
            {
                json = await AuthHttp.PostJsonAsync(ep.Resolve(ep.XstsUrl), payload, null, ct).ConfigureAwait(false);
            }
            catch (AuthException ex)
            {
                throw new AuthException(ex.ErrorCode, XstsErrorText(ex.ErrorCode) ?? ex.Message, ex.HttpStatus, ex);
            }

            var token = (string)json["Token"];
            var uhs = FirstUserHash(json);
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(uhs))
                throw new AuthException("xsts_failed", "XSTS 授权失败：未返回 Token/UserHash");

            var xuid = null as string;
            try { xuid = (string)json["DisplayClaims"]["xui"][0]["xid"]; } catch { }
            return new XstsResult { Token = token, UserHash = uhs, Xuid = xuid };
        }

        private static async Task<McToken> LoginMinecraftAsync(string userHash, string xstsToken, AuthEndpoints ep, CancellationToken ct)
        {
            var payload = new Dictionary<string, object>
            {
                { "identityToken", "XBL3.0 x=" + userHash + ";" + xstsToken }
            };

            JObject json;
            try
            {
                json = await AuthHttp.PostJsonAsync(ep.Resolve(ep.McLoginUrl), payload, null, ct).ConfigureAwait(false);
            }
            catch (AuthException ex)
            {
                throw new AuthException(ex.ErrorCode,
                    ex.HttpStatus == 401 ? "该账号无权访问 Minecraft 服务（可能未购买 Java 版）" : ex.Message,
                    ex.HttpStatus, ex);
            }

            var token = (string)json["access_token"];
            if (string.IsNullOrEmpty(token))
                throw new AuthException("mc_login_failed", "Minecraft 登录失败：未返回 access_token");

            int expiresIn;
            int.TryParse((string)json["expires_in"] ?? "0", out expiresIn);
            return new McToken
            {
                Token = token,
                ExpiresAtUtc = DateTime.UtcNow.AddSeconds(expiresIn > 0 ? expiresIn : 86400)
            };
        }

        private static async Task<McProfile> GetProfileAsync(string mcToken, AuthEndpoints ep, CancellationToken ct)
        {
            JObject json;
            try
            {
                json = await AuthHttp.GetJsonAsync(ep.Resolve(ep.McProfileUrl), mcToken, ct).ConfigureAwait(false);
            }
            catch (AuthException ex)
            {
                if (ex.HttpStatus == 404)
                    throw new AuthException("no_minecraft_ownership",
                        "该微软账号没有 Minecraft Java 版（未购买或档案不存在）。请确认已购买，或改用离线模式登录。", 404, ex);
                throw;
            }

            var id = (string)json["id"];
            var name = (string)json["name"];
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name))
                throw new AuthException("no_minecraft_profile", "无法读取 Minecraft 档案（id/name 为空）");

            var skin = null as string;
            try
            {
                var skins = (JArray)json["skins"];
                if (skins != null && skins.Count > 0)
                    skin = (string)skins[0]["url"];
            }
            catch { }

            return new McProfile { Id = id, Name = name, SkinUrl = skin };
        }

        private static string FirstUserHash(JObject json)
        {
            try { return (string)json["DisplayClaims"]["xui"][0]["uhs"]; }
            catch { return null; }
        }

        private static string XstsErrorText(string code)
        {
            switch (code)
            {
                case "2148916233":
                    return "该微软账号尚未创建 Xbox 档案。请先在 https://xbox.com 登录一次并完善档案后重试。";
                case "2148916235":
                    return "该账号所在地区不支持 Xbox Live。";
                case "2148916236":
                case "2148916237":
                    return "该账号需要完成年龄验证（成人确认）。";
                case "2148916238":
                    return "该账号为未成年人账号，需要先加入家庭组才能登录。";
                default:
                    return null;
            }
        }
    }
}