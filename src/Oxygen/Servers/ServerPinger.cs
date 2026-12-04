using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Oxygen.Servers
{
    /// <summary>单个服务器的状态查询结果。</summary>
    public class ServerStatus
    {
        public string Host { get; set; }
        public int Port { get; set; }
        public bool Online { get; set; }
        public string Error { get; set; }
        public string Motd { get; set; }
        public int OnlinePlayers { get; set; }
        public int MaxPlayers { get; set; }
        public string VersionName { get; set; }
        public int Protocol { get; set; }
        public string Favicon { get; set; }
        public int LatencyMs { get; set; }
        public List<string> PlayerNames { get; set; } = new List<string>();

        public string Address { get { return Host + ":" + Port; } }

        public string ToText()
        {
            if (!Online) return Address + "  离线  (" + (Error ?? "无法连接") + ")";
            var sb = new StringBuilder();
            sb.Append(Address);
            sb.Append("  ").Append(LatencyMs).Append("ms");
            sb.Append("  ").Append(OnlinePlayers).Append("/").Append(MaxPlayers).Append(" 在线");
            if (!string.IsNullOrEmpty(VersionName)) sb.Append("  ").Append(VersionName);
            if (!string.IsNullOrEmpty(Motd)) sb.Append(Environment.NewLine).Append("    ").Append(Motd.Replace("\n", " / "));
            if (PlayerNames.Count > 0)
                sb.Append(Environment.NewLine).Append("    玩家: ").Append(string.Join(", ", PlayerNames));
            return sb.ToString();
        }
    }

    /// <summary>
    /// Minecraft Java 版服务器状态查询（Server List Ping，1.7+ 协议）。
    /// 一次性可并发查询多个服务器，用于服务器列表展示。
    /// </summary>
    public static class ServerPinger
    {
        public const int DefaultProtocol = 47;
        private const int TimeoutMs = 8000;

        /// <summary>解析 host:port（支持 IPv6 的 [::1]:25565 写法）。</summary>
        public static void SplitAddress(string address, out string host, out int port)
        {
            host = (address ?? "").Trim();
            port = 25565;
            if (host.Length == 0) return;

            if (host.StartsWith("[", StringComparison.Ordinal))
            {
                var close = host.IndexOf(']');
                if (close > 0)
                {
                    var rest = host.Substring(close + 1);
                    host = host.Substring(1, close - 1);
                    if (rest.StartsWith(":", StringComparison.Ordinal))
                    {
                        int p;
                        if (int.TryParse(rest.Substring(1), out p)) port = p;
                    }
                    return;
                }
            }

            var idx = host.LastIndexOf(':');
            if (idx > 0 && host.IndexOf(':') == idx)
            {
                int p;
                if (int.TryParse(host.Substring(idx + 1), out p))
                {
                    port = p;
                    host = host.Substring(0, idx);
                }
            }
        }

        /// <summary>查询单个服务器状态（永不抛异常，失败时返回 Online=false）。</summary>
        public static async Task<ServerStatus> PingAsync(string address, int protocolVersion = DefaultProtocol,
            CancellationToken ct = default(CancellationToken))
        {
            string host;
            int port;
            SplitAddress(address, out host, out port);

            var status = new ServerStatus { Host = host, Port = port };
            if (string.IsNullOrEmpty(host))
            {
                status.Error = "地址为空";
                return status;
            }

            var sw = Stopwatch.StartNew();
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeoutMs);
                try
                {
                    using (var tcp = new TcpClient())
                    {
                        await tcp.ConnectAsync(host, port).ConfigureAwait(false);
                        using (var stream = tcp.GetStream())
                        {
                            var json = await QueryStatusAsync(stream, host, port, protocolVersion, timeout.Token).ConfigureAwait(false);
                            status.LatencyMs = (int)sw.ElapsedMilliseconds;
                            ParseJson(json, status);
                            status.Online = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    status.Error = ex is OperationCanceledException ? "连接超时" : ex.Message;
                    status.Online = false;
                }
            }
            return status;
        }

        /// <summary>并发查询多个服务器（按输入顺序返回）。</summary>
        public static async Task<List<ServerStatus>> PingAllAsync(IEnumerable<string> addresses,
            int protocolVersion = DefaultProtocol, CancellationToken ct = default(CancellationToken))
        {
            var tasks = new List<Task<ServerStatus>>();
            foreach (var addr in addresses)
                tasks.Add(PingAsync(addr, protocolVersion, ct));
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            return new List<ServerStatus>(results);
        }

        private static async Task<string> QueryStatusAsync(Stream stream, string host, int port, int protocolVersion, CancellationToken ct)
        {
            // 1) Handshake
            using (var ms = new MemoryStream())
            {
                WriteVarInt(ms, 0x00);
                WriteVarInt(ms, protocolVersion);
                WriteString(ms, host);
                WriteVarInt(ms, port);
                WriteVarInt(ms, 1);
                await WritePacketAsync(stream, ms.ToArray(), ct).ConfigureAwait(false);
            }

            // 2) Status Request
            using (var ms = new MemoryStream())
            {
                WriteVarInt(ms, 0x00);
                await WritePacketAsync(stream, ms.ToArray(), ct).ConfigureAwait(false);
            }

            // 3) 读取状态响应
            var packet = await ReadPacketAsync(stream, ct).ConfigureAwait(false);
            using (var ms = new MemoryStream(packet))
            {
                var packetId = ReadVarInt(ms);
                if (packetId != 0x00) throw new IOException("意外的数据包 ID: " + packetId);
                return ReadString(ms);
            }
        }

        private static async Task WritePacketAsync(Stream stream, byte[] payload, CancellationToken ct)
        {
            using (var ms = new MemoryStream())
            {
                WriteVarInt(ms, payload.Length);
                var buffer = ms.ToArray();
                await stream.WriteAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                await stream.WriteAsync(payload, 0, payload.Length, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
        }

        private static async Task<byte[]> ReadPacketAsync(Stream stream, CancellationToken ct)
        {
            var length = await ReadVarIntAsync(stream, ct).ConfigureAwait(false);
            if (length < 0 || length > 8 * 1024 * 1024) throw new IOException("数据包长度非法: " + length);
            var buffer = new byte[length];
            var read = 0;
            while (read < length)
            {
                var n = await stream.ReadAsync(buffer, read, length - read, ct).ConfigureAwait(false);
                if (n <= 0) throw new EndOfStreamException("连接被服务器关闭");
                read += n;
            }
            return buffer;
        }

        private static async Task<int> ReadVarIntAsync(Stream stream, CancellationToken ct)
        {
            var buffer = new byte[1];
            int value = 0, shift = 0;
            while (true)
            {
                var n = await stream.ReadAsync(buffer, 0, 1, ct).ConfigureAwait(false);
                if (n <= 0) throw new EndOfStreamException("连接被服务器关闭");
                var b = buffer[0];
                value |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
                if (shift > 35) throw new IOException("VarInt 过长");
            }
            return value;
        }

        private static void WriteVarInt(Stream stream, int value)
        {
            var v = (uint)value;
            do
            {
                var b = (byte)(v & 0x7F);
                v >>= 7;
                if (v != 0) b |= 0x80;
                stream.WriteByte(b);
            } while (v != 0);
        }

        private static int ReadVarInt(Stream stream)
        {
            int value = 0, shift = 0;
            while (true)
            {
                var b = stream.ReadByte();
                if (b < 0) throw new EndOfStreamException("数据提前结束");
                value |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
                if (shift > 35) throw new IOException("VarInt 过长");
            }
            return value;
        }

        private static void WriteString(Stream stream, string value)
        {
            var bytes = new UTF8Encoding(false).GetBytes(value ?? "");
            WriteVarInt(stream, bytes.Length);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static string ReadString(Stream stream)
        {
            var len = ReadVarInt(stream);
            if (len < 0 || len > 32767) throw new IOException("字符串长度非法: " + len);
            var buffer = new byte[len];
            var read = 0;
            while (read < len)
            {
                var n = stream.Read(buffer, read, len - read);
                if (n <= 0) throw new EndOfStreamException("字符串数据提前结束");
                read += n;
            }
            return new UTF8Encoding(false).GetString(buffer);
        }

        private static void ParseJson(string json, ServerStatus status)
        {
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Exception ex)
            {
                status.Error = "状态响应不是合法 JSON: " + ex.Message;
                return;
            }

            var version = root["version"] as JObject;
            if (version != null)
            {
                status.VersionName = (string)version["name"];
                var protocol = version["protocol"];
                if (protocol != null && protocol.Type == JTokenType.Integer) status.Protocol = (int)protocol;
            }

            var players = root["players"] as JObject;
            if (players != null)
            {
                status.OnlinePlayers = ToInt(players["online"]);
                status.MaxPlayers = ToInt(players["max"]);
                var sample = players["sample"] as JArray;
                if (sample != null)
                    foreach (var item in sample)
                    {
                        var name = item is JObject ? (string)((JObject)item)["name"] : (string)item;
                        if (!string.IsNullOrEmpty(name)) status.PlayerNames.Add(name);
                    }
            }

            status.Motd = FlattenChat(root["description"]);
            status.Favicon = (string)root["favicon"];
        }

        private static int ToInt(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return 0;
            int n;
            return token.Type == JTokenType.Integer ? (int)token : (int.TryParse(token.ToString(), out n) ? n : 0);
        }

        /// <summary>把聊天组件（字符串或 text/extra/translate 对象）压平为纯文本。</summary>
        public static string FlattenChat(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return "";
            if (token.Type == JTokenType.String) return (string)token;

            var sb = new StringBuilder();
            var obj = token as JObject;
            if (obj == null) return token.ToString();

            var text = obj["text"];
            if (text != null && text.Type != JTokenType.Null) sb.Append(text.ToString());

            var translate = obj["translate"];
            if (translate != null && translate.Type != JTokenType.Null)
                sb.Append(translate.ToString());

            var extra = obj["extra"] as JArray;
            if (extra != null)
                foreach (var item in extra) sb.Append(FlattenChat(item));

            return sb.ToString();
        }
    }
}