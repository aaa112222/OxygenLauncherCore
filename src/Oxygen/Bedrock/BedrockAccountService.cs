using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Oxygen.Authentication;

namespace Oxygen.Bedrock
{
    /// <summary>基岩版账号（与 Java 版账号完全分离，避免互相覆盖）。</summary>
    public class BedrockAccount
    {
        public string Xuid { get; set; }
        public string Gamertag { get; set; }

        [JsonIgnore] public string RefreshToken { get; set; }
        [JsonIgnore] public string AccessToken { get; set; }
        [JsonIgnore] public DateTime AccessTokenExpiresAtUtc { get; set; }
        [JsonIgnore] public DateTime SavedAtUtc { get; set; }

        public string DisplayName => string.IsNullOrEmpty(Gamertag) ? (string.IsNullOrEmpty(Xuid) ? "基岩版账号" : "XUID " + Xuid) : Gamertag;

        public string ToText()
        {
            return DisplayName + "（XUID " + (Xuid ?? "?") + "）";
        }
    }

    /// <summary>
    /// 基岩版账号与 Xbox 票据服务：设备码登录 → 换票 → 票据缓存/刷新。
    /// client_id 只从配置读取（authClientId），核心不内置任何凭据；
    /// refresh_token 与 XSTS 票据都用 Windows DPAPI（CurrentUser）加密落盘。
    /// 启动前调用 EnsureCredentialsAsync 即可保证票据有效。
    /// </summary>
    public class BedrockAccountService
    {
        private const string DpapiPrefix = "dpapi:";
        private const string PlainPrefix = "plain:";

        private readonly string _rootDir;
        private readonly Func<string> _clientId;
        private readonly Func<AuthEndpoints> _endpoints;

        private BedrockCredentials _cached;

        public BedrockAccountService(string rootDir, Func<string> clientId, Func<AuthEndpoints> endpoints)
        {
            if (string.IsNullOrWhiteSpace(rootDir)) throw new ArgumentException("账号目录为空", nameof(rootDir));
            _rootDir = rootDir;
            _clientId = clientId;
            _endpoints = endpoints;
        }

        public string AuthDir => Path.Combine(_rootDir, "auth");

        /// <summary>多账号存储文件（{ active, accounts[] }）。</summary>
        public string AccountsPath => Path.Combine(AuthDir, "accounts.json");

        /// <summary>旧版单账号文件；仅用于自动迁移。</summary>
        public string AccountPath => Path.Combine(AuthDir, "account.json");

        /// <summary>当前激活账号的标识（XUID 或 Gamertag）；未设置时为 null。</summary>
        public string ActiveKey
        {
            get
            {
                var store = LoadStore();
                return store?.Active;
            }
        }

        /// <summary>最近一次成功换取并校验过的票据（内存缓存）。</summary>
        public BedrockCredentials CachedCredentials => _cached;

        public string ResolveClientId()
        {
            var id = _clientId != null ? _clientId() : null;
            if (string.IsNullOrWhiteSpace(id))
                throw new AuthException("missing_client_id",
                    "未配置 authClientId。请在 <mc>/Oxygen/config.json 填写你自己的 Azure 应用 client_id（公开标识，不是密码）。");
            return id.Trim();
        }

        private AuthEndpoints Endpoints => _endpoints != null ? _endpoints() : AuthEndpoints.Default();

        /// <summary>第一步：申请设备码，前端展示 UserCode 与 VerificationUri。</summary>
        public Task<DeviceCodeChallenge> StartDeviceCodeAsync(CancellationToken ct = default(CancellationToken))
        {
            var auth = new MicrosoftAuth(ResolveClientId(), Endpoints);
            return auth.StartDeviceCodeAsync(ct);
        }

        /// <summary>第二步：等待授权完成，换取基岩版票据并落盘账号。</summary>
        public async Task<BedrockCredentials> CompleteDeviceCodeAsync(DeviceCodeChallenge challenge,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            if (challenge == null) throw new ArgumentNullException(nameof(challenge));

            var auth = new MicrosoftAuth(ResolveClientId(), Endpoints);
            var ms = await auth.WaitForTokenAsync(challenge, progress, ct).ConfigureAwait(false);
            return await SignInWithMsTokenAsync(ms, progress, ct).ConfigureAwait(false);
        }

        /// <summary>一步完成设备码登录（申请 + 轮询）。</summary>
        public async Task<BedrockCredentials> LoginAsync(IProgress<string> progress = null,
            CancellationToken ct = default(CancellationToken))
        {
            var challenge = await StartDeviceCodeAsync(ct).ConfigureAwait(false);
            progress?.Report(challenge.ToText());
            return await CompleteDeviceCodeAsync(challenge, progress, ct).ConfigureAwait(false);
        }

        /// <summary>
        /// 保证票据有效：优先用内存/磁盘缓存，其次用 refresh_token 静默刷新，最后用未过期的 access_token。
        /// 全部不可用时抛 AuthException("reauth_required")，前端应引导重新登录。
        /// </summary>
        public async Task<BedrockCredentials> EnsureCredentialsAsync(BedrockAccount account = null, bool forceRefresh = false,
            IProgress<string> progress = null, CancellationToken ct = default(CancellationToken))
        {
            if (!forceRefresh)
            {
                var cached = _cached ?? LoadTicketCache(account != null ? account.Xuid : null);
                if (IsValid(cached))
                {
                    _cached = cached;
                    return cached;
                }
            }

            account = account ?? LoadAccount();
            if (account == null)
                throw new AuthException("no_account", "还没有登录基岩版账号，请先执行 bedrock login");

            if (!string.IsNullOrEmpty(account.RefreshToken))
            {
                progress?.Report("刷新微软令牌…");
                var auth = new MicrosoftAuth(ResolveClientId(), Endpoints);
                var ms = await auth.RefreshAsync(account.RefreshToken, ct).ConfigureAwait(false);
                return await SignInWithMsTokenAsync(ms, progress, ct, account).ConfigureAwait(false);
            }

            if (!string.IsNullOrEmpty(account.AccessToken) && account.AccessTokenExpiresAtUtc > DateTime.UtcNow.AddMinutes(5))
            {
                progress?.Report("使用已保存的微软令牌换票…");
                return await ExchangeAsync(account.AccessToken, account, progress, ct).ConfigureAwait(false);
            }

            throw new AuthException("reauth_required", "基岩版账号的令牌已失效，请重新执行 bedrock login");
        }

        /// <summary>直接用调用方提供的微软 access_token 换基岩版票据（不落盘）。</summary>
        public async Task<BedrockCredentials> LoginWithTokenAsync(string msaAccessToken, string identityPublicKey = null,
            CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(msaAccessToken))
                throw new AuthException("missing_msa_token", "缺少微软访问令牌");

            var cred = await BedrockAuth.LoginAsync(msaAccessToken, Endpoints, identityPublicKey, ct).ConfigureAwait(false);
            _cached = cred;
            SaveTicketCache(cred);
            return cred;
        }

        private async Task<BedrockCredentials> SignInWithMsTokenAsync(MsTokenResponse ms, IProgress<string> progress,
            CancellationToken ct, BedrockAccount existing = null)
        {
            var account = existing ?? new BedrockAccount();
            if (ms.ExpiresInSeconds > 0)
                account.AccessTokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(ms.ExpiresInSeconds);
            else
                account.AccessTokenExpiresAtUtc = DateTime.UtcNow.AddHours(1);

            var cred = await ExchangeAsync(ms.AccessToken, account, progress, ct).ConfigureAwait(false);
            account.AccessToken = ms.AccessToken;
            account.RefreshToken = ms.RefreshToken ?? account.RefreshToken;
            account.Xuid = cred.Xuid ?? account.Xuid;
            account.SavedAtUtc = DateTime.UtcNow;
            SaveAccount(account);
            return cred;
        }

        private async Task<BedrockCredentials> ExchangeAsync(string msaAccessToken, BedrockAccount account,
            IProgress<string> progress, CancellationToken ct)
        {
            progress?.Report("换取 Xbox Live / XSTS 票据…");
            var cred = await BedrockAuth.LoginAsync(msaAccessToken, Endpoints, null, ct).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(account.Xuid) && !string.IsNullOrEmpty(cred.Xuid) &&
                !string.Equals(account.Xuid, cred.Xuid, StringComparison.OrdinalIgnoreCase))
                throw new AuthException("account_mismatch", "换票得到的 XUID 与已保存账号不一致，请重新登录");

            _cached = cred;
            SaveTicketCache(cred);
            return cred;
        }

        private static bool IsValid(BedrockCredentials cred)
        {
            return cred != null && !string.IsNullOrEmpty(cred.XstsToken) &&
                   cred.ExpiresAtUtc > DateTime.UtcNow.AddMinutes(5);
        }

        /// <summary>读取当前激活的基岩版账号（refresh_token 已解密）。</summary>
        public BedrockAccount LoadAccount()
        {
            var store = LoadStore();
            if (store == null || store.Accounts == null || store.Accounts.Count == 0) return null;
            var record = store.Accounts.FirstOrDefault(r => Match(r, store.Active)) ?? store.Accounts[0];
            return ToAccount(record);
        }

        /// <summary>读取全部已保存的基岩版账号（按保存顺序）。</summary>
        public List<BedrockAccount> LoadAllAccounts()
        {
            var store = LoadStore();
            if (store == null || store.Accounts == null) return new List<BedrockAccount>();
            return store.Accounts.Select(ToAccount).Where(a => a != null).ToList();
        }

        /// <summary>把某个已保存账号设为当前账号（XUID 或 Gamertag）；找不到返回 false。</summary>
        public bool SwitchAccount(string nameOrXuid)
        {
            if (string.IsNullOrWhiteSpace(nameOrXuid)) return false;
            var store = LoadStore();
            if (store?.Accounts == null) return false;
            if (!store.Accounts.Any(r => Match(r, nameOrXuid))) return false;
            store.Active = nameOrXuid;
            WriteStore(store);
            _cached = null;
            return true;
        }

        /// <summary>删除指定账号（XUID 或 Gamertag）；删除当前账号时自动切到下一个。</summary>
        public bool RemoveAccount(string nameOrXuid)
        {
            if (string.IsNullOrWhiteSpace(nameOrXuid)) return false;
            var store = LoadStore();
            if (store?.Accounts == null) return false;

            var target = store.Accounts.FirstOrDefault(r => Match(r, nameOrXuid));
            if (target == null) return false;
            store.Accounts.Remove(target);

            try { if (File.Exists(TicketPath(target.Xuid))) File.Delete(TicketPath(target.Xuid)); } catch { }
            _cached = null;

            if (Match(target, store.Active) || string.IsNullOrEmpty(store.Active))
                store.Active = store.Accounts.Count > 0 ? (store.Accounts[0].Xuid ?? store.Accounts[0].Gamertag) : null;

            if (store.Accounts.Count == 0) LogoutAll();
            else WriteStore(store);
            return true;
        }

        /// <summary>保存基岩版账号（按 XUID 或 Gamertag 更新已有记录）并设为当前账号。</summary>
        public void SaveAccount(BedrockAccount account)
        {
            if (account == null) throw new ArgumentNullException(nameof(account));
            Util.EnsureDirectory(AuthDir);

            var store = LoadStore() ?? new AccountFile();
            if (store.Accounts == null) store.Accounts = new List<AccountRecord>();

            var record = ToRecord(account);
            var index = store.Accounts.FindIndex(r => SameAccount(r, record));
            if (index >= 0) store.Accounts[index] = record;
            else store.Accounts.Add(record);

            store.Active = !string.IsNullOrEmpty(record.Xuid) ? record.Xuid : record.Gamertag;
            WriteStore(store);
            _cached = null;

            // 迁移完成后清理旧版单账号文件
            try { if (File.Exists(AccountPath)) File.Delete(AccountPath); } catch { }
        }

        /// <summary>登出当前账号（保留其他账号）。</summary>
        public void Logout()
        {
            var account = LoadAccount();
            if (account == null)
            {
                LogoutAll();
                return;
            }
            RemoveAccount(!string.IsNullOrEmpty(account.Xuid) ? account.Xuid : account.Gamertag);
        }

        /// <summary>清除全部基岩版账号与票据缓存。</summary>
        public void LogoutAll()
        {
            _cached = null;
            try { if (File.Exists(AccountsPath)) File.Delete(AccountsPath); } catch { }
            try { if (File.Exists(AccountPath)) File.Delete(AccountPath); } catch { }
            try
            {
                if (Directory.Exists(AuthDir))
                    foreach (var f in Directory.GetFiles(AuthDir, "ticket-*.json"))
                        File.Delete(f);
            }
            catch { }
        }

        private AccountFile LoadStore()
        {
            try
            {
                if (File.Exists(AccountsPath))
                {
                    var file = JsonConvert.DeserializeObject<AccountFile>(File.ReadAllText(AccountsPath, Encoding.UTF8));
                    if (file != null)
                    {
                        if (file.Accounts == null) file.Accounts = new List<AccountRecord>();
                        return file;
                    }
                }

                // 旧版单账号文件迁移：首次读取时落盘为新结构并清理旧文件
                if (File.Exists(AccountPath))
                {
                    var single = JsonConvert.DeserializeObject<AccountRecord>(File.ReadAllText(AccountPath, Encoding.UTF8));
                    if (single == null) return null;
                    var migrated = new AccountFile
                    {
                        Active = !string.IsNullOrEmpty(single.Xuid) ? single.Xuid : single.Gamertag,
                        Accounts = new List<AccountRecord> { single }
                    };
                    try
                    {
                        WriteStore(migrated);
                        try { File.SetAttributes(AccountPath, FileAttributes.Normal); } catch { }
                        File.Delete(AccountPath);
                    }
                    catch { /* 落盘失败时仍返回内存结构，下次读取再迁移 */ }
                    return migrated;
                }
            }
            catch
            {
                return null;
            }
            return null;
        }

        private void WriteStore(AccountFile store)
        {
            Util.EnsureDirectory(AuthDir);
            if (File.Exists(AccountsPath))
            {
                try { File.SetAttributes(AccountsPath, FileAttributes.Normal); } catch { }
            }
            File.WriteAllText(AccountsPath, JsonConvert.SerializeObject(store, Formatting.Indented),
                new UTF8Encoding(false));
            try { new FileInfo(AccountsPath).Attributes |= FileAttributes.Hidden; } catch { }
        }

        private static bool SameAccount(AccountRecord a, AccountRecord b)
        {
            if (!string.IsNullOrEmpty(a.Xuid) && !string.IsNullOrEmpty(b.Xuid) &&
                string.Equals(a.Xuid, b.Xuid, StringComparison.OrdinalIgnoreCase))
                return true;
            return string.Equals(a.Gamertag, b.Gamertag, StringComparison.OrdinalIgnoreCase) &&
                   !string.IsNullOrEmpty(a.Gamertag);
        }

        private static bool Match(AccountRecord record, string key)
        {
            if (record == null || string.IsNullOrWhiteSpace(key)) return false;
            return string.Equals(record.Xuid, key, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(record.Gamertag, key, StringComparison.OrdinalIgnoreCase);
        }

        private static BedrockAccount ToAccount(AccountRecord record)
        {
            if (record == null) return null;
            if (string.IsNullOrEmpty(record.Xuid) && string.IsNullOrEmpty(record.RefreshTokenProtected)) return null;
            return new BedrockAccount
            {
                Xuid = record.Xuid,
                Gamertag = record.Gamertag,
                RefreshToken = Unprotect(record.RefreshTokenProtected),
                AccessTokenExpiresAtUtc = record.AccessTokenExpiresAtUtc,
                SavedAtUtc = record.SavedAtUtc
            };
        }

        private static AccountRecord ToRecord(BedrockAccount account)
        {
            return new AccountRecord
            {
                Xuid = account.Xuid,
                Gamertag = account.Gamertag,
                RefreshTokenProtected = Protect(account.RefreshToken),
                AccessTokenExpiresAtUtc = account.AccessTokenExpiresAtUtc,
                SavedAtUtc = account.SavedAtUtc == default(DateTime) ? DateTime.UtcNow : account.SavedAtUtc
            };
        }

        private string TicketPath(string xuid)
        {
            return Path.Combine(AuthDir, "ticket-" + Util.SafeFileName(xuid ?? "default") + ".json");
        }

        private BedrockCredentials LoadTicketCache(string xuid)
        {
            try
            {
                var path = TicketPath(xuid);
                if (!File.Exists(path)) return null;
                var record = JsonConvert.DeserializeObject<TicketRecord>(File.ReadAllText(path, Encoding.UTF8));
                if (record == null) return null;
                var json = Unprotect(record.Payload);
                if (string.IsNullOrEmpty(json)) return null;
                var cred = JsonConvert.DeserializeObject<BedrockCredentials>(json);
                return IsValid(cred) ? cred : null;
            }
            catch
            {
                return null;
            }
        }

        private void SaveTicketCache(BedrockCredentials cred)
        {
            try
            {
                if (!IsValid(cred)) return;
                Util.EnsureDirectory(AuthDir);
                var record = new TicketRecord
                {
                    Xuid = cred.Xuid,
                    Payload = Protect(JsonConvert.SerializeObject(cred)),
                    SavedAtUtc = DateTime.UtcNow
                };
                File.WriteAllText(TicketPath(cred.Xuid), JsonConvert.SerializeObject(record, Formatting.Indented),
                    new UTF8Encoding(false));
            }
            catch
            {
                // 缓存失败不影响启动
            }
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
            if (!value.StartsWith(DpapiPrefix, StringComparison.Ordinal)) return value;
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

        private class AccountFile
        {
            [JsonProperty("active")] public string Active { get; set; }
            [JsonProperty("accounts")] public List<AccountRecord> Accounts { get; set; } = new List<AccountRecord>();
        }

        private class AccountRecord
        {
            [JsonProperty("xuid")] public string Xuid { get; set; }
            [JsonProperty("gamertag")] public string Gamertag { get; set; }
            [JsonProperty("refreshToken")] public string RefreshTokenProtected { get; set; }
            [JsonProperty("accessTokenExpiresAtUtc")] public DateTime AccessTokenExpiresAtUtc { get; set; }
            [JsonProperty("savedAtUtc")] public DateTime SavedAtUtc { get; set; }
        }

        private class TicketRecord
        {
            [JsonProperty("xuid")] public string Xuid { get; set; }
            [JsonProperty("payload")] public string Payload { get; set; }
            [JsonProperty("savedAtUtc")] public DateTime SavedAtUtc { get; set; }
        }
    }
}