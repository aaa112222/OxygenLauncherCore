using System;
using System.Text;
using Newtonsoft.Json;

namespace Oxygen.Authentication
{
    /// <summary>
    /// 一个可直接用于启动游戏的账号。前端拿到本对象后调用 ApplyTo(LaunchSettings) 即可，
    /// 不需要自己拼 uuid / accessToken。
    /// </summary>
    public class MinecraftAccount
    {
        /// <summary>游戏内玩家名。</summary>
        public string Name { get; set; }

        /// <summary>玩家 UUID（带连字符）。</summary>
        public string Uuid { get; set; }

        /// <summary>用于 --accessToken 的令牌；离线账号为占位值 "0"。</summary>
        public string AccessToken { get; set; }

        /// <summary>msa（微软正版）| offline（离线）| external（外置登录）。</summary>
        public string UserType { get; set; } = "msa";

        /// <summary>外置登录（第三方 Yggdrasil）的认证基址；仅 UserType=external 时有值。</summary>
        public string ExternalAuthBase { get; set; }

        /// <summary>Xbox 用户 ID，正版账号才有。</summary>
        public string Xuid { get; set; }

        /// <summary>皮肤地址（64x64 PNG），可能为空。</summary>
        public string SkinUrl { get; set; }

        /// <summary>Minecraft 访问令牌过期时间（UTC）。离线账号为 DateTime.MaxValue。</summary>
        public DateTime ExpiresAtUtc { get; set; }

        /// <summary>登录完成时间（UTC）。</summary>
        public DateTime LoggedInAtUtc { get; set; }

        /// <summary>是否为离线账号。</summary>
        [JsonIgnore]
        public bool IsOffline
        {
            get { return string.Equals(UserType, "offline", StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>是否为外置登录账号。</summary>
        [JsonIgnore]
        public bool IsExternal
        {
            get { return string.Equals(UserType, ExternalAuth.UserType, StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>访问令牌是否已过期（离线账号恒为 false）。</summary>
        [JsonIgnore]
        public bool IsExpired
        {
            get { return !IsOffline && !IsExternal && ExpiresAtUtc != default(DateTime) && ExpiresAtUtc <= DateTime.UtcNow; }
        }

        /// <summary>微软 refresh_token，仅用于静默续期与持久化，不对外序列化。</summary>
        [JsonIgnore]
        public string RefreshToken { get; set; }

        /// <summary>把账号写入启动参数，省去前端手工赋值。</summary>
        public LaunchSettings ApplyTo(LaunchSettings settings, string versionId = null)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            settings.PlayerName = Name;
            settings.Uuid = string.IsNullOrEmpty(Uuid) ? "00000000000000000000000000000000" : Uuid;
            settings.AccessToken = string.IsNullOrEmpty(AccessToken) ? "0" : AccessToken;
            if (!string.IsNullOrEmpty(versionId)) settings.VersionId = versionId;
            return settings;
        }

        /// <summary>新建一个已填充账号信息的启动参数对象。</summary>
        public LaunchSettings CreateSettings(string versionId)
        {
            return ApplyTo(new LaunchSettings(), versionId);
        }

        public string ToText()
        {
            var sb = new StringBuilder();
            var kind = IsOffline ? "离线" : (IsExternal ? "外置登录" : "微软正版");
            sb.AppendLine("账号: " + Name + "  (" + kind + ")");
            sb.AppendLine("UUID: " + Uuid);
            if (IsExternal && !string.IsNullOrEmpty(ExternalAuthBase))
                sb.AppendLine("认证服务器: " + ExternalAuthBase);
            if (!IsOffline)
            {
                if (!string.IsNullOrEmpty(Xuid)) sb.AppendLine("XUID: " + Xuid);
                if (!string.IsNullOrEmpty(SkinUrl)) sb.AppendLine("皮肤: " + SkinUrl);
                if (!IsExternal)
                    sb.AppendLine("令牌过期: " + (ExpiresAtUtc == default(DateTime) ? "未知" : ExpiresAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")));
            }
            return sb.ToString().TrimEnd();
        }
    }
}