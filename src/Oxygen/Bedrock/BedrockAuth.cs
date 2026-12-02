using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Oxygen.Authentication;

namespace Oxygen.Bedrock
{
    /// <summary>
    /// 基岩版（MCBE）Xbox 认证链路。
    /// 与 Java 版的关键区别：XSTS 的依赖方是 http://xboxlive.com（而不是 Minecraft 服务），
    /// 换票后不请求 api.minecraftservices.com，而是把 XSTS 票据 + EC 身份公钥提交到
    /// multiplayer.minecraft.net/authentication 获取多人游戏证书链。
    /// 本类不保存任何凭据，所有令牌都由调用方传入。
    /// </summary>
    public static class BedrockAuth
    {
        public static async Task<BedrockCredentials> LoginAsync(string msaAccessToken,
            AuthEndpoints endpoints = null, string identityPublicKey = null,
            CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(msaAccessToken))
                throw new AuthException("missing_msa_token", "缺少微软访问令牌");

            var ep = endpoints ?? AuthEndpoints.Default();

            var xblToken = await AuthenticateXblAsync(msaAccessToken, ep, ct).ConfigureAwait(false);
            var xsts = await AuthorizeXstsAsync(xblToken, ep, ct).ConfigureAwait(false);

            var publicKey = string.IsNullOrWhiteSpace(identityPublicKey)
                ? CreateIdentityPublicKey()
                : identityPublicKey.Trim();

            var payload = new Dictionary<string, object>
            {
                { "identityPublicKey", publicKey },
                { "token", "XBL3.0 x=" + xsts.UserHash + ";" + xsts.Token }
            };

            var json = await AuthHttp.PostJsonAsync(ep.Resolve(ep.BedrockAuthUrl), payload, null, ct).ConfigureAwait(false);

            return new BedrockCredentials
            {
                Xuid = xsts.Xuid,
                UserHash = xsts.UserHash,
                XstsToken = xsts.Token,
                IdentityPublicKey = publicKey,
                ChainJson = json.ToString(Newtonsoft.Json.Formatting.None),
                ExpiresAtUtc = DateTime.UtcNow.AddHours(12)
            };
        }

        private static async Task<string> AuthenticateXblAsync(string msaAccessToken, AuthEndpoints ep, CancellationToken ct)
        {
            var payload = new Dictionary<string, object>
            {
                {
                    "Properties", new Dictionary<string, object>
                    {
                        { "AuthMethod", "RPS" },
                        { "SiteName", "user.auth.xboxlive.com" },
                        { "RpsTicket", "d=" + msaAccessToken }
                    }
                },
                { "RelyingParty", "http://auth.xboxlive.com" },
                { "TokenType", "JWT" }
            };

            var json = await AuthHttp.PostJsonAsync(ep.Resolve(ep.XblUrl), payload, null, ct).ConfigureAwait(false);
            var token = (string)json["Token"];
            if (string.IsNullOrEmpty(token))
                throw new AuthException("xbl_failed", "Xbox Live 认证失败：未返回 Token");
            return token;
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
                { "RelyingParty", ep.BedrockXstsRelyingParty },
                { "TokenType", "JWT" }
            };

            JObject json;
            try
            {
                json = await AuthHttp.PostJsonAsync(ep.Resolve(ep.XstsUrl), payload, null, ct).ConfigureAwait(false);
            }
            catch (AuthException ex)
            {
                throw new AuthException(ex.ErrorCode, BedrockXstsErrorText(ex.ErrorCode) ?? ex.Message, ex.HttpStatus, ex);
            }

            var token = (string)json["Token"];
            var uhs = FirstUserHash(json);
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(uhs))
                throw new AuthException("xsts_failed", "基岩版 XSTS 授权失败：未返回 Token/UserHash");

            string xuid = null;
            try { xuid = (string)json["DisplayClaims"]["xui"][0]["xid"]; } catch { }
            return new XstsResult { Token = token, UserHash = uhs, Xuid = xuid };
        }

        private static string FirstUserHash(JObject json)
        {
            try
            {
                var uhs = json["DisplayClaims"]["xui"][0]["uhs"];
                return uhs != null ? (string)uhs : null;
            }
            catch
            {
                return null;
            }
        }

        private static string BedrockXstsErrorText(string code)
        {
            switch ((code ?? "").ToLowerInvariant())
            {
                case "2148916233": return "该微软账号没有 Xbox 档案，请先在 Xbox 官网创建档案";
                case "2148916235": return "Xbox Live 在您所在地区不可用";
                case "2148916238": return "账号为未成年人，需要成人账号加入家庭组";
                default: return null;
            }
        }

        private class XstsResult
        {
            public string Token;
            public string UserHash;
            public string Xuid;
        }

        /// <summary>
        /// 生成基岩版身份公钥：EC P-384 密钥对，导出为 Base64 DER SubjectPublicKeyInfo。
        /// 基岩版多人认证只要求公钥，私钥用于后续对客户端消息签名（由调用方保管）。
        /// </summary>
        public static string CreateIdentityPublicKey()
        {
            using (var key = CngKey.Create(CngAlgorithm.ECDsaP384, null, new CngKeyCreationParameters
                   {
                       KeyUsage = CngKeyUsages.Signing,
                       ExportPolicy = CngExportPolicies.AllowPlaintextExport
                   }))
            {
                var blob = key.Export(CngKeyBlobFormat.EccPublicBlob);
                var cb = BitConverter.ToInt32(blob, 4);
                var x = new byte[cb];
                var y = new byte[cb];
                Buffer.BlockCopy(blob, 8, x, 0, cb);
                Buffer.BlockCopy(blob, 8 + cb, y, 0, cb);
                return Convert.ToBase64String(BuildSubjectPublicKeyInfo(x, y));
            }
        }

        private static byte[] BuildSubjectPublicKeyInfo(byte[] x, byte[] y)
        {
            var algId = new byte[]
            {
                0x06, 0x07, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x02, 0x01,
                0x06, 0x05, 0x2B, 0x81, 0x04, 0x00, 0x22
            };

            var point = new byte[1 + x.Length + y.Length];
            point[0] = 0x04;
            Buffer.BlockCopy(x, 0, point, 1, x.Length);
            Buffer.BlockCopy(y, 0, point, 1 + x.Length, y.Length);

            var bitString = new byte[2 + point.Length];
            bitString[0] = 0x03;
            bitString[1] = (byte)point.Length;
            Buffer.BlockCopy(point, 0, bitString, 2, point.Length);

            var innerSeqContent = new byte[algId.Length + bitString.Length];
            Buffer.BlockCopy(algId, 0, innerSeqContent, 0, algId.Length);
            Buffer.BlockCopy(bitString, 0, innerSeqContent, algId.Length, bitString.Length);

            var innerSeq = new byte[2 + innerSeqContent.Length];
            innerSeq[0] = 0x30;
            innerSeq[1] = (byte)innerSeqContent.Length;
            Buffer.BlockCopy(innerSeqContent, 0, innerSeq, 2, innerSeqContent.Length);

            var outer = new byte[2 + innerSeq.Length];
            outer[0] = 0x30;
            outer[1] = (byte)innerSeq.Length;
            Buffer.BlockCopy(innerSeq, 0, outer, 2, innerSeq.Length);
            return outer;
        }
    }
}