using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace Oxygen.Authentication
{
    /// <summary>
    /// 多账号持久化，保存在 &lt;mc&gt;/Oxygen/accounts.json。
    /// 结构为 { active, accounts[] }，同时兼容旧的单账号格式（单条记录）。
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

        /// <summary>读取当前账号（active）；不存在或损坏时返回 null。兼容旧版单账号文件。</summary>
        public MinecraftAccount Load()
        {
            var data = LoadStore();
            if (data == null || data.Accounts == null || data.Accounts.Count == 0) return null;
            var record = data.Accounts.FirstOrDefault(r => Match(r, data.Active)) ?? data.Accounts[0];
            return ToAccount(record);
        }

        /// <summary>读取全部已保存账号（按保存顺序）。</summary>
        public List<MinecraftAccount> LoadAll()
        {
            var data = LoadStore();
            if (data == null || data.Accounts == null) return new List<MinecraftAccount>();
            return data.Accounts.Select(ToAccount).Where(a => a != null).ToList();
        }

        /// <summary>当前激活账号的标识（名字或 UUID）；未设置时为 null。</summary>
        public string ActiveKey
        {
            get
            {
                var data = LoadStore();
                return data?.Active;
            }
        }

        /// <summary>写入/更新账号并设为当前账号（按 UUID 或 名字+类型 匹配已有记录）。</summary>
        public void Save(MinecraftAccount account)
        {
            if (account == null) throw new ArgumentNullException(nameof(account));

            var data = LoadStore() ?? new AccountFile();
            if (data.Accounts == null) data.Accounts = new List<AccountRecord>();

            var record = ToRecord(account);
            var index = data.Accounts.FindIndex(r => SameAccount(r, record));
            if (index >= 0) data.Accounts[index] = record;
            else data.Accounts.Add(record);
            data.Active = account.Name;

            Write(data);
        }

        /// <summary>把某个已保存账号设为当前账号；找不到返回 false。</summary>
        public bool SetActive(string nameOrUuid)
        {
            if (string.IsNullOrWhiteSpace(nameOrUuid)) return false;
            var data = LoadStore();
            if (data?.Accounts == null) return false;
            if (!data.Accounts.Any(r => Match(r, nameOrUuid))) return false;
            data.Active = nameOrUuid;
            Write(data);
            return true;
        }

        /// <summary>删除指定账号（名字或 UUID）；若删除的是当前账号则自动切到下一个。</summary>
        public bool Remove(string nameOrUuid)
        {
            if (string.IsNullOrWhiteSpace(nameOrUuid)) return false;
            var data = LoadStore();
            if (data?.Accounts == null) return false;

            var removed = data.Accounts.RemoveAll(r => Match(r, nameOrUuid)) > 0;
            if (!removed) return false;

            if (KeyMatches(data.Active, nameOrUuid) || string.IsNullOrEmpty(data.Active))
                data.Active = data.Accounts.Count > 0 ? data.Accounts[0].Name : null;

            if (data.Accounts.Count == 0) Clear();
            else Write(data);
            return true;
        }

        /// <summary>删除全部已保存账号。</summary>
        public void Clear()
        {
            try { if (File.Exists(_path)) File.Delete(_path); } catch { }
        }

        private AccountFile LoadStore()
        {
            try
            {
                if (!File.Exists(_path)) return null;
                var text = File.ReadAllText(_path, Encoding.UTF8);

                // 新格式：带 accounts 数组
                if (text.Contains("\"accounts\""))
                {
                    var file = JsonConvert.DeserializeObject<AccountFile>(text);
                    if (file != null && file.Accounts != null) return file;
                }

                // 旧格式：单条记录
                var single = JsonConvert.DeserializeObject<AccountRecord>(text);
                if (single == null || string.IsNullOrEmpty(single.Name)) return null;
                return new AccountFile
                {
                    Active = single.Name,
                    Accounts = new List<AccountRecord> { single }
                };
            }
            catch
            {
                return null;
            }
        }

        private void Write(AccountFile data)
        {
            var dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Util.EnsureDirectory(dir);

            var json = JsonConvert.SerializeObject(data, Formatting.Indented);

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

        private static bool SameAccount(AccountRecord a, AccountRecord b)
        {
            if (!string.IsNullOrEmpty(a.Uuid) && !string.IsNullOrEmpty(b.Uuid) &&
                string.Equals(a.Uuid, b.Uuid, StringComparison.OrdinalIgnoreCase))
                return true;
            return string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(a.UserType ?? "msa", b.UserType ?? "msa", StringComparison.OrdinalIgnoreCase);
        }

        private static bool KeyMatches(string a, string b)
        {
            return !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
                   string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Match(AccountRecord record, string key)
        {
            if (record == null || string.IsNullOrWhiteSpace(key)) return false;
            return string.Equals(record.Name, key, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(record.Uuid, key, StringComparison.OrdinalIgnoreCase);
        }

        private static MinecraftAccount ToAccount(AccountRecord record)
        {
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
                RefreshToken = Unprotect(record.RefreshTokenProtected),
                ExternalAuthBase = record.ExternalAuthBase
            };
        }

        private static AccountRecord ToRecord(MinecraftAccount account)
        {
            return new AccountRecord
            {
                UserType = account.UserType,
                Name = account.Name,
                Uuid = account.Uuid,
                Xuid = account.Xuid,
                SkinUrl = account.SkinUrl,
                AccessToken = account.IsOffline ? "0" : account.AccessToken,
                ExpiresAtUtc = account.ExpiresAtUtc,
                RefreshTokenProtected = Protect(account.RefreshToken),
                ExternalAuthBase = account.ExternalAuthBase,
                SavedAtUtc = DateTime.UtcNow
            };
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

        private class AccountFile
        {
            [JsonProperty("active")] public string Active { get; set; }
            [JsonProperty("accounts")] public List<AccountRecord> Accounts { get; set; } = new List<AccountRecord>();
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
            [JsonProperty("externalAuthBase")] public string ExternalAuthBase { get; set; }
            [JsonProperty("savedAtUtc")] public DateTime SavedAtUtc { get; set; }
        }
    }
}