using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Oxygen.Authentication
{
    /// <summary>微软设备码登录的一次性挑战信息，直接给前端展示即可（无需浏览器回调地址）。</summary>
    public class DeviceCodeChallenge
    {
        /// <summary>内部轮询用，不要展示给用户。</summary>
        public string DeviceCode { get; set; }

        /// <summary>给用户抄写的短码，例如 ABCD-EFGH。</summary>
        public string UserCode { get; set; }

        /// <summary>用户需要打开的网址，例如 https://microsoft.com/devicelogin。</summary>
        public string VerificationUri { get; set; }

        /// <summary>有效期（秒）。</summary>
        public int ExpiresInSeconds { get; set; }

        /// <summary>轮询间隔（秒），服务端可能要求增大。</summary>
        public int IntervalSeconds { get; set; }

        /// <summary>服务端给的可直接展示的完整提示文案（含网址与短码）。</summary>
        public string Message { get; set; }

        public DateTime ExpiresAtUtc { get; set; }

        public string ToText()
        {
            return string.IsNullOrEmpty(Message)
                ? "请在浏览器打开 " + VerificationUri + " 并输入代码 " + UserCode
                : Message;
        }
    }

    /// <summary>微软身份平台令牌响应。</summary>
    public class MsTokenResponse
    {
        [JsonProperty("access_token")] public string AccessToken { get; set; }
        [JsonProperty("refresh_token")] public string RefreshToken { get; set; }
        [JsonProperty("expires_in")] public int ExpiresInSeconds { get; set; }
        [JsonProperty("token_type")] public string TokenType { get; set; }
        [JsonProperty("scope")] public string Scope { get; set; }

        [JsonIgnore] public DateTime ExpiresAtUtc { get; set; }

        [JsonIgnore] public bool IsExpired => ExpiresAtUtc != default(DateTime) && ExpiresAtUtc <= DateTime.UtcNow;
    }

    /// <summary>
    /// 微软账号登录（OAuth 2.0 设备码流程）。
    /// 只需要一个 Azure 应用的 client_id —— 这是公开标识符，不是密钥，没有任何 client_secret 参与，
    /// 因此不会把任何凭据写死在程序里：client_id 由配置文件 authClientId 提供，用户令牌只在运行时产生。
    /// </summary>
    public class MicrosoftAuth
    {
        private readonly string _clientId;
        private readonly AuthEndpoints _endpoints;

        public MicrosoftAuth(string clientId, AuthEndpoints endpoints = null)
        {
            if (string.IsNullOrWhiteSpace(clientId))
                throw new AuthException("missing_client_id",
                    "未配置 authClientId。请在 <mc>/Oxygen/config.json 填写你自己的 Azure 应用 client_id（公开标识，不是密码），详见 README「登录」章节。");
            _clientId = clientId.Trim();
            _endpoints = endpoints ?? AuthEndpoints.Default();
        }

        private string DeviceCodeUrl { get { return _endpoints.Resolve(_endpoints.DeviceCodeUrl); } }
        private string TokenUrl { get { return _endpoints.Resolve(_endpoints.TokenUrl); } }
        private string Scope { get { return _endpoints.Scope; } }

        /// <summary>第一步：申请设备码。返回后由前端展示 UserCode / VerificationUri。</summary>
        public async Task<DeviceCodeChallenge> StartDeviceCodeAsync(CancellationToken ct = default(CancellationToken))
        {
            var form = new Dictionary<string, string>
            {
                { "client_id", _clientId },
                { "scope", Scope }
            };

            var json = await AuthHttp.PostFormAsync(DeviceCodeUrl, form, ct).ConfigureAwait(false);
            var challenge = new DeviceCodeChallenge
            {
                DeviceCode = (string)json["device_code"],
                UserCode = (string)json["user_code"],
                VerificationUri = (string)json["verification_uri"] ?? (string)json["verification_url"],
                Message = (string)json["message"],
                ExpiresInSeconds = ToInt(json["expires_in"]),
                IntervalSeconds = ToInt(json["interval"])
            };
            if (string.IsNullOrEmpty(challenge.DeviceCode))
                throw new AuthException("invalid_device_code_response", "微软未返回 device_code，请稍后重试");
            if (challenge.IntervalSeconds <= 0) challenge.IntervalSeconds = 5;
            challenge.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, challenge.ExpiresInSeconds));
            return challenge;
        }

        /// <summary>
        /// 第二步：阻塞轮询直到用户完成授权。pending 时通过 progress 报告状态；
        /// 前端只需 await 本方法，无需自己实现轮询计时。
        /// </summary>
        public async Task<MsTokenResponse> WaitForTokenAsync(DeviceCodeChallenge challenge,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            if (challenge == null) throw new ArgumentNullException(nameof(challenge));

            var interval = Math.Max(1, challenge.IntervalSeconds);
            var deadline = challenge.ExpiresAtUtc == default(DateTime)
                ? DateTime.UtcNow.AddSeconds(900)
                : challenge.ExpiresAtUtc;

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (DateTime.UtcNow >= deadline)
                    throw new AuthException("expired_token", "设备码已过期，请重新发起登录");

                try
                {
                    return await PollOnceAsync(challenge.DeviceCode, ct).ConfigureAwait(false);
                }
                catch (AuthException ex) when (ex.ErrorCode == "authorization_pending")
                {
                    progress?.Report("等待用户在浏览器完成授权…");
                }
                catch (AuthException ex) when (ex.ErrorCode == "slow_down")
                {
                    interval += 5;
                    progress?.Report("服务端要求降低轮询频率，间隔调整为 " + interval + " 秒");
                }

                await Task.Delay(TimeSpan.FromSeconds(interval), ct).ConfigureAwait(false);
            }
        }

        /// <summary>用 refresh_token 静默续期（长期未登录时会返回 invalid_grant，需要重新走设备码流程）。</summary>
        public async Task<MsTokenResponse> RefreshAsync(string refreshToken, CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(refreshToken))
                throw new AuthException("no_refresh_token", "缺少 refresh_token，无法静默登录");

            var form = new Dictionary<string, string>
            {
                { "client_id", _clientId },
                { "grant_type", "refresh_token" },
                { "refresh_token", refreshToken },
                { "scope", Scope }
            };

            var json = await AuthHttp.PostFormAsync(TokenUrl, form, ct).ConfigureAwait(false);
            var token = ReadToken(json);
            if (string.IsNullOrEmpty(token.RefreshToken)) token.RefreshToken = refreshToken;
            return token;
        }

        private async Task<MsTokenResponse> PollOnceAsync(string deviceCode, CancellationToken ct)
        {
            var form = new Dictionary<string, string>
            {
                { "client_id", _clientId },
                { "grant_type", "urn:ietf:params:oauth:grant-type:device_code" },
                { "device_code", deviceCode }
            };

            var json = await AuthHttp.PostFormAsync(TokenUrl, form, ct).ConfigureAwait(false);
            return ReadToken(json);
        }

        private static MsTokenResponse ReadToken(JObject json)
        {
            var accessToken = (string)json["access_token"];
            if (string.IsNullOrEmpty(accessToken))
                throw new AuthException("invalid_token_response", "微软未返回 access_token");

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
    }
}