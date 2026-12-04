using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Oxygen.Authentication
{
    /// <summary>
    /// 外置登录（第三方 Yggdrasil，如 LittleSkin / Blessing Skin）。
    /// 只做标准 Yggdrasil 的 authenticate / refresh / validate，登录结果统一转成 MinecraftAccount。
    /// </summary>
    public static class ExternalAuth
    {
        public const string UserType = "external";

        /// <summary>规范化认证基址：去掉末尾斜杠；未写协议时补 https。</summary>
        public static string NormalizeBase(string baseUrl)
        {
            if (string.IsNullOrWhiteSpace(baseUrl)) return null;
            var b = baseUrl.Trim().TrimEnd('/');
            if (!b.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !b.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                b = "https://" + b;
            return b;
        }

        /// <summary>用用户名/邮箱 + 密码登录外置认证服务器。</summary>
        public static async Task<MinecraftAccount> LoginAsync(string baseUrl, string username, string password,
            string clientToken = null, CancellationToken ct = default(CancellationToken))
        {
            var b = NormalizeBase(baseUrl);
            if (b == null) throw new AuthException("no_endpoint", "未配置外置登录地址");
            if (string.IsNullOrWhiteSpace(username)) throw new AuthException("no_username", "用户名不能为空");

            var form = new Dictionary<string, string>
            {
                { "username", username },
                { "password", password ?? "" },
                { "clientToken", clientToken ?? Guid.NewGuid().ToString().Replace("-", "") },
                { "requestUser", "true" }
            };
            // agent 为嵌套对象，需用 JSON 体提交
            var payload = new JObject
            {
                ["username"] = username,
                ["password"] = password ?? "",
                ["clientToken"] = form["clientToken"],
                ["requestUser"] = true,
                ["agent"] = new JObject { ["name"] = "Minecraft", ["version"] = 1 }
            };

            var json = await AuthHttp.PostJsonAsync(b + "/authserver/authenticate", payload, null, ct).ConfigureAwait(false);
            return FromResponse(json, b);
        }

        /// <summary>用 accessToken 静默续期；成功后返回新账号（含新令牌）。</summary>
        public static async Task<MinecraftAccount> RefreshAsync(string baseUrl, MinecraftAccount account,
            string clientToken = null, CancellationToken ct = default(CancellationToken))
        {
            if (account == null) throw new ArgumentNullException(nameof(account));
            var b = NormalizeBase(baseUrl);
            if (b == null) throw new AuthException("no_endpoint", "未配置外置登录地址");

            var payload = new JObject
            {
                ["accessToken"] = account.AccessToken,
                ["clientToken"] = clientToken ?? "",
                ["requestUser"] = true
            };
            var json = await AuthHttp.PostJsonAsync(b + "/authserver/refresh", payload, null, ct).ConfigureAwait(false);
            var result = FromResponse(json, b);
            result.RefreshToken = account.RefreshToken ?? account.AccessToken;
            return result;
        }

        /// <summary>校验 accessToken 是否仍然有效（服务端返回 204 表示有效）。</summary>
        public static async Task<bool> ValidateAsync(string baseUrl, string accessToken,
            string clientToken = null, CancellationToken ct = default(CancellationToken))
        {
            var b = NormalizeBase(baseUrl);
            if (b == null || string.IsNullOrEmpty(accessToken)) return false;
            try
            {
                await AuthHttp.PostJsonAsync(b + "/authserver/validate", new JObject
                {
                    ["accessToken"] = accessToken,
                    ["clientToken"] = clientToken ?? ""
                }, null, ct).ConfigureAwait(false);
                return true;
            }
            catch (AuthException)
            {
                return false;
            }
        }

        /// <summary>查询皮肤地址（失败时返回 null，不影响登录）。</summary>
        public static async Task<string> FetchSkinUrlAsync(string baseUrl, string uuid, string accessToken,
            CancellationToken ct = default(CancellationToken))
        {
            var b = NormalizeBase(baseUrl);
            if (b == null || string.IsNullOrEmpty(uuid)) return null;
            try
            {
                var clean = uuid.Replace("-", "");
                var json = await AuthHttp.GetJsonAsync(b + "/sessionserver/session/minecraft/profile/" + clean,
                    accessToken, ct).ConfigureAwait(false);
                var props = json?["properties"] as JArray;
                if (props == null) return null;
                foreach (var p in props)
                {
                    if (string.Equals((string)p["name"], "textures", StringComparison.OrdinalIgnoreCase))
                    {
                        var value = (string)p["value"];
                        if (string.IsNullOrEmpty(value)) continue;
                        var decoded = System.Text.Encoding.UTF8.GetString(
                            Convert.FromBase64String(value));
                        var textures = JObject.Parse(decoded)?["textures"]?["SKIN"]?["url"];
                        return textures?.ToString();
                    }
                }
            }
            catch { }
            return null;
        }

        private static MinecraftAccount FromResponse(JObject json, string baseUrl)
        {
            if (json == null) throw new AuthException("empty_response", "认证服务器返回空响应");
            var accessToken = (string)json["accessToken"];
            var selected = json["selectedProfile"];
            if (selected == null) throw new AuthException("no_profile", "该账号尚未绑定 Minecraft 角色（请先在认证网站创建角色）");

            var rawUuid = (string)selected["id"];
            var name = (string)selected["name"];
            return new MinecraftAccount
            {
                Name = name,
                Uuid = InsertDashes(rawUuid),
                AccessToken = accessToken,
                UserType = UserType,
                SkinUrl = null,
                ExpiresAtUtc = DateTime.MaxValue,
                LoggedInAtUtc = DateTime.UtcNow,
                RefreshToken = accessToken,
                ExternalAuthBase = baseUrl
            };
        }

        private static string InsertDashes(string uuid)
        {
            if (string.IsNullOrEmpty(uuid)) return uuid;
            var clean = uuid.Replace("-", "");
            if (clean.Length != 32) return uuid;
            return clean.Substring(0, 4) + "-" + clean.Substring(4, 4) + "-" + clean.Substring(8, 4) + "-" +
                   clean.Substring(12, 4) + "-" + clean.Substring(16, 12);
        }
    }
}