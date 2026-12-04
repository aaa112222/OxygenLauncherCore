using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Oxygen.Bedrock
{
    /// <summary>基岩版服务器状态（RakNet 无连接 ping 结果）。</summary>
    public class BedrockServerStatus
    {
        public string Host { get; set; }
        public int Port { get; set; }
        public bool Online { get; set; }
        public string Error { get; set; }

        /// <summary>MOTD 第一行（含 § 颜色代码，按原样保留）。</summary>
        public string Motd { get; set; }

        /// <summary>MOTD 第二行（部分服务器提供）。</summary>
        public string MotdLine2 { get; set; }

        /// <summary>协议号（如 671）。</summary>
        public int ProtocolVersion { get; set; }

        /// <summary>游戏版本字符串（如 1.20.10）。</summary>
        public string VersionName { get; set; }

        public int OnlinePlayers { get; set; }
        public int MaxPlayers { get; set; }
        public string ServerId { get; set; }
        public string Edition { get; set; }
        public string GameMode { get; set; }
        public int LatencyMs { get; set; }

        public string Address => Port == 19132 ? Host : Host + ":" + Port;

        public string ToText()
        {
            if (!Online) return Address + " 离线" + (string.IsNullOrEmpty(Error) ? "" : "（" + Error + "）");
            var sb = new StringBuilder();
            sb.Append(Address).Append(" 在线 ").Append(LatencyMs).Append("ms");
            sb.Append("  人数 ").Append(OnlinePlayers).Append("/").Append(MaxPlayers);
            if (!string.IsNullOrEmpty(VersionName)) sb.Append("  版本 ").Append(VersionName);
            if (!string.IsNullOrEmpty(Motd)) sb.Append("  ").Append(Clean(Motd));
            if (!string.IsNullOrEmpty(MotdLine2)) sb.Append("  ").Append(Clean(MotdLine2));
            return sb.ToString();
        }

        private static string Clean(string motd)
        {
            var sb = new StringBuilder(motd.Length);
            for (int i = 0; i < motd.Length; i++)
            {
                if (motd[i] == '§' && i + 1 < motd.Length) { i++; continue; }
                sb.Append(motd[i]);
            }
            return sb.ToString().Trim();
        }
    }

    /// <summary>
    /// 基岩版服务器 ping（RakNet Unconnected Ping / Pong）。
    /// 与 Java 版 TCP ping 完全独立：走 UDP，默认端口 19132。
    /// </summary>
    public static class BedrockPinger
    {
        public const int DefaultPort = 19132;
        private const byte UnconnectedPing = 0x01;
        private const byte UnconnectedPong = 0x1c;

        /// <summary>解析 "host" / "host:port" / "[ipv6]:port" 形式的地址。</summary>
        public static void ParseAddress(string address, out string host, out int port)
        {
            host = (address ?? "").Trim();
            port = DefaultPort;
            if (host.Length == 0) return;

            if (host.StartsWith("[", StringComparison.Ordinal))
            {
                var end = host.IndexOf(']');
                if (end > 0)
                {
                    var p = host.Substring(end + 1).TrimStart(':');
                    host = host.Substring(1, end - 1);
                    int parsed;
                    if (int.TryParse(p, out parsed) && parsed > 0 && parsed < 65536) port = parsed;
                }
                return;
            }

            var idx = host.LastIndexOf(':');
            if (idx > 0 && host.IndexOf(':') == idx)
            {
                int parsed;
                if (int.TryParse(host.Substring(idx + 1), out parsed) && parsed > 0 && parsed < 65536)
                {
                    port = parsed;
                    host = host.Substring(0, idx);
                }
            }
        }

        public static async Task<BedrockServerStatus> PingAsync(string address, int timeoutMs = 3000,
            CancellationToken ct = default(CancellationToken))
        {
            string host;
            int port;
            ParseAddress(address, out host, out port);
            var status = new BedrockServerStatus { Host = host, Port = port };
            if (string.IsNullOrEmpty(host))
            {
                status.Error = "地址为空";
                return status;
            }

            try
            {
                var sw = Stopwatch.StartNew();
                using (var udp = new UdpClient(AddressFamily.InterNetwork))
                {
                    udp.Client.ReceiveTimeout = timeoutMs;
                    var target = await ResolveAsync(host).ConfigureAwait(false);
                    if (target == null)
                    {
                        status.Error = "无法解析主机名";
                        return status;
                    }
                    udp.Connect(new IPEndPoint(target, port));

                    var packet = BuildPing();
                    await udp.SendAsync(packet, packet.Length).ConfigureAwait(false);

                    var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                    while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
                    {
                        var receiveTask = udp.ReceiveAsync();
                        var delay = (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);
                        var completed = await Task.WhenAny(receiveTask, Task.Delay(delay, ct)).ConfigureAwait(false);
                        if (completed != receiveTask)
                        {
                            status.Error = "连接超时";
                            return status;
                        }

                        var result = receiveTask.Result;
                        if (result.Buffer == null || result.Buffer.Length == 0) continue;
                        if (result.Buffer[0] != UnconnectedPong) continue;

                        status.LatencyMs = (int)sw.ElapsedMilliseconds;
                        status.Online = true;
                        ParsePong(result.Buffer, status);
                        return status;
                    }

                    status.Error = "连接超时";
                    return status;
                }
            }
            catch (OperationCanceledException)
            {
                status.Error = "已取消";
                return status;
            }
            catch (Exception ex)
            {
                status.Error = ex.Message;
                return status;
            }
        }

        /// <summary>批量 ping（并发，结果按输入顺序返回）。</summary>
        public static async Task<List<BedrockServerStatus>> PingAllAsync(IEnumerable<string> addresses,
            int timeoutMs = 3000, CancellationToken ct = default(CancellationToken))
        {
            var list = (addresses ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
            var tasks = list.Select(a => PingAsync(a, timeoutMs, ct)).ToList();
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            return results.ToList();
        }

        private static byte[] BuildPing()
        {
            // 0x01 | time(8, 大端) | client guid(8, 大端)
            var packet = new byte[17];
            packet[0] = UnconnectedPing;
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            WriteInt64BE(packet, 1, now);
            var guid = (ulong)Math.Abs(Guid.NewGuid().GetHashCode());
            WriteInt64BE(packet, 9, (long)guid);
            return packet;
        }

        private static void WriteInt64BE(byte[] buffer, int offset, long value)
        {
            buffer[offset] = (byte)(value >> 56);
            buffer[offset + 1] = (byte)(value >> 48);
            buffer[offset + 2] = (byte)(value >> 40);
            buffer[offset + 3] = (byte)(value >> 32);
            buffer[offset + 4] = (byte)(value >> 24);
            buffer[offset + 5] = (byte)(value >> 16);
            buffer[offset + 6] = (byte)(value >> 8);
            buffer[offset + 7] = (byte)value;
        }

        private static void ParsePong(byte[] buffer, BedrockServerStatus status)
        {
            // 0x1c | time(8) | server guid(8) | 长度(2, 小端) | 字符串
            var offset = 1 + 8 + 8;
            if (buffer.Length < offset + 2) return;
            var length = buffer[offset] | (buffer[offset + 1] << 8);
            offset += 2;
            if (length <= 0 || offset + length > buffer.Length) length = buffer.Length - offset;

            var payload = Encoding.UTF8.GetString(buffer, offset, length);
            var parts = payload.Split(';');

            status.Edition = Field(parts, 0);
            status.Motd = Field(parts, 1);
            int protocol;
            if (int.TryParse(Field(parts, 2), out protocol)) status.ProtocolVersion = protocol;
            status.VersionName = Field(parts, 3);
            int online;
            if (int.TryParse(Field(parts, 4), out online)) status.OnlinePlayers = online;
            int max;
            if (int.TryParse(Field(parts, 5), out max)) status.MaxPlayers = max;
            status.ServerId = Field(parts, 6);
            status.MotdLine2 = Field(parts, 7);
            status.GameMode = Field(parts, 8);
        }

        private static string Field(string[] parts, int index)
        {
            return parts.Length > index ? parts[index] : null;
        }

        private static async Task<IPAddress> ResolveAsync(string host)
        {
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip)) return ip;
            try
            {
                var addresses = await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
                return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ??
                       addresses.FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }
    }
}