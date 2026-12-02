using System;
using System.Security.Cryptography;
using System.Text;

namespace Oxygen.Authentication
{
    /// <summary>离线（未验证）账号：不联网，UUID 由玩家名派生，与 Java 版离线服务器算法一致。</summary>
    public static class OfflineAccount
    {
        public static MinecraftAccount Create(string playerName)
        {
            if (string.IsNullOrWhiteSpace(playerName))
                throw new ArgumentException("玩家名不能为空", nameof(playerName));

            var name = playerName.Trim();
            if (name.Length > 16)
                throw new ArgumentException("玩家名最长 16 个字符", nameof(playerName));

            return new MinecraftAccount
            {
                Name = name,
                Uuid = ComputeUuid(name),
                AccessToken = "0",
                UserType = "offline",
                ExpiresAtUtc = DateTime.MaxValue,
                LoggedInAtUtc = DateTime.UtcNow
            };
        }

        /// <summary>MD5("OfflinePlayer:" + name)，按大端字节序格式化为带连字符的 UUID（与 Java UUID.toString 一致）。</summary>
        public static string ComputeUuid(string playerName)
        {
            byte[] hash;
            using (var md5 = MD5.Create())
                hash = md5.ComputeHash(Encoding.UTF8.GetBytes("OfflinePlayer:" + playerName));

            hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
            hash[8] = (byte)((hash[8] & 0x3F) | 0x80);

            var sb = new StringBuilder(36);
            for (var i = 0; i < 16; i++)
            {
                if (i == 4 || i == 6 || i == 8 || i == 10) sb.Append('-');
                sb.Append(hash[i].ToString("x2"));
            }
            return sb.ToString();
        }
    }
}