using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace Oxygen.Authentication
{
    /// <summary>
    /// 账号持久化，保存在 &lt;mc&gt;/Oxygen/accounts.json。
    /// refresh_token 默认用 Windows DPAPI（CurrentUser 范围）加密；加密不可用时降级为明文并在 ToText 中提示。
    /// </summary>
    public class AccountStore
    {
        public const string FileName = "accounts.json";
        private const string DpapiPrefix = "dpapi:";
        private const string PlainPrefix = "plain:";

        private readonly string _path;

        public AccountStore(string minecraftDirectory)
        {
            var dir = System.IO.Path.Combine(minecraftDirectory ?? "", "Oxygen");
            _path = System.IO.Path.Combine(dir, FileName);
        }

        public string Path { get { return _path; } }

        /// <summary>读取已保存账号；不存在或损坏时返回 null。</summary>
        public MinecraftAccount Load()
        {
            try
            {
                if (!File.Exists(_path)) return null;
                var record = JsonConvert.DeserializeObject<AccountRecord>(File.ReadAllText(_path, Encoding.UTF8));
                if (record == null || string.IsNullOrEmpty(record.Name)) return null;

                return new MinecraftAccount
                {
                    Name = record.Name,
                    Uuid = record.Uuid,
                    UserType = string.IsNullOrEmpty(record.UserType) ? "msa" : record.UserType,
                    Xuid = record.Xuid,
                    SkinUrl = record.SkinUrl,
                    AccessToken = record.AccessToken,
                    ExpiresAtUtc = record.ExpiresAtUtc,
                    LoggedInAtUtc = record.SavedAtUtc,
                    RefreshToken = Unprotect(record.RefreshTokenProtected)
                };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>写入账号（覆盖原有记录）。</summary>
        public void Save(MinecraftAccount account)
        {
            if (account == null) throw new ArgumentNullException(nameof(account));

            var record = new AccountRecord
            {
                UserType = account.UserType,
                Name = account.Name,
                Uuid = account.Uuid,
                Xuid = account.Xuid,
                SkinUrl = account.SkinUrl,
                AccessToken = account.IsOffline ? "0" : account.AccessToken,
                ExpiresAtUtc = account.ExpiresAtUtc,
                RefreshTokenProtected = Protect(account.RefreshToken),
                SavedAtUtc = DateTime.UtcNow
            };

            var dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Util.EnsureDirectory(dir);

            var json = JsonConvert.SerializeObject(record, Formatting.Indented);

            // Windows 下对 Hidden 文件执行 CreateAlways 会被拒绝，写前先还原属性
            if (File.Exists(_path))
            {
                try { File.SetAttributes(_path, FileAttributes.Normal); } catch { }
            }
            File.WriteAllText(_path, json, new UTF8Encoding(false));

            try
            {
                var info = new FileInfo(_path);
                info.Attributes |= FileAttributes.Hidden;
            }
            catch { }
        }

        /// <summary>删除已保存账号。</summary>
        public void Clear()
        {
            try { if (File.Exists(_path)) File.Delete(_path); } catch { }
        }

        private static string Protect(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            try
            {
                var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser);
                return DpapiPrefix + Convert.ToBase64String(bytes);
            }
            catch
            {
                return PlainPrefix + value;
            }
        }

        private static string Unprotect(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            if (value.StartsWith(PlainPrefix, StringComparison.Ordinal))
                return value.Substring(PlainPrefix.Length);
            if (value.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            {
                try
                {
                    var bytes = ProtectedData.Unprotect(
                        Convert.FromBase64String(value.Substring(DpapiPrefix.Length)), null, DataProtectionScope.CurrentUser);
                    return Encoding.UTF8.GetString(bytes);
                }
                catch
                {
                    return null;
                }
            }
            return value;
        }

        private class AccountRecord
        {
            [JsonProperty("userType")] public string UserType { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("uuid")] public string Uuid { get; set; }
            [JsonProperty("xuid")] public string Xuid { get; set; }
            [JsonProperty("skinUrl")] public string SkinUrl { get; set; }
            [JsonProperty("accessToken")] public string AccessToken { get; set; }
            [JsonProperty("expiresAtUtc")] public DateTime ExpiresAtUtc { get; set; }
            [JsonProperty("refreshToken")] public string RefreshTokenProtected { get; set; }
            [JsonProperty("savedAtUtc")] public DateTime SavedAtUtc { get; set; }
        }
    }
}