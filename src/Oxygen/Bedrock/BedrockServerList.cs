using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace Oxygen.Bedrock
{
    /// <summary>基岩版服务器列表条目。</summary>
    public class BedrockServerEntry
    {
        /// <summary>显示名称（为空时等于地址）。</summary>
        [JsonProperty("name")] public string Name { get; set; }

        /// <summary>地址，支持 host / host:port / [ipv6]:port。</summary>
        [JsonProperty("address")] public string Address { get; set; }

        [JsonProperty("notes")] public string Notes { get; set; }

        /// <summary>是否在列表中隐藏。</summary>
        [JsonProperty("hidden")] public bool Hidden { get; set; }

        public BedrockServerEntry() { }

        public BedrockServerEntry(string name, string address)
        {
            Name = name;
            Address = address;
        }

        [JsonIgnore]
        public string DisplayName
        {
            get { return string.IsNullOrWhiteSpace(Name) ? Address : Name; }
        }

        public override string ToString()
        {
            return DisplayName + "  (" + Address + ")";
        }
    }

    /// <summary>
    /// 基岩版服务器列表持久化，保存在 &lt;bedrock&gt;/servers.json。
    /// 与 Java 版的 servers.dat（NBT）完全独立：基岩版没有原版服务器列表文件，因此用 JSON 自持。
    /// </summary>
    public class BedrockServerList
    {
        public const string FileName = "servers.json";

        private readonly string _path;

        public BedrockServerList(string bedrockDirectory)
        {
            _path = Path.Combine(bedrockDirectory ?? "", FileName);
        }

        public string FilePath { get { return _path; } }

        public List<BedrockServerEntry> Entries { get; private set; } = new List<BedrockServerEntry>();

        /// <summary>读取服务器列表；文件不存在或损坏时返回空列表（不抛异常）。</summary>
        public static BedrockServerList Load(string bedrockDirectory)
        {
            var list = new BedrockServerList(bedrockDirectory);
            list.Reload();
            return list;
        }

        public void Reload()
        {
            Entries = new List<BedrockServerEntry>();
            try
            {
                if (!File.Exists(_path)) return;
                var file = JsonConvert.DeserializeObject<ServerFile>(File.ReadAllText(_path, Encoding.UTF8));
                if (file?.Servers == null) return;
                Entries = file.Servers
                    .Where(s => !string.IsNullOrWhiteSpace(s.Address))
                    .ToList();
            }
            catch
            {
                Entries = new List<BedrockServerEntry>();
            }
        }

        public void Save()
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Util.EnsureDirectory(dir);
            var file = new ServerFile
            {
                Servers = Entries.Where(e => !string.IsNullOrWhiteSpace(e.Address)).ToList()
            };
            File.WriteAllText(_path, JsonConvert.SerializeObject(file, Formatting.Indented), new UTF8Encoding(false));
        }

        /// <summary>添加服务器；地址重复时更新名称与备注。</summary>
        public BedrockServerEntry Add(string name, string address, string notes = null)
        {
            if (string.IsNullOrWhiteSpace(address)) throw new ArgumentException("服务器地址不能为空", nameof(address));
            var existing = Find(address);
            if (existing != null)
            {
                if (!string.IsNullOrWhiteSpace(name)) existing.Name = name.Trim();
                if (!string.IsNullOrWhiteSpace(notes)) existing.Notes = notes;
                Save();
                return existing;
            }

            var entry = new BedrockServerEntry(string.IsNullOrWhiteSpace(name) ? address.Trim() : name.Trim(), address.Trim())
            {
                Notes = notes
            };
            Entries.Add(entry);
            Save();
            return entry;
        }

        /// <summary>按地址或名称查找。</summary>
        public BedrockServerEntry Find(string nameOrAddress)
        {
            if (string.IsNullOrWhiteSpace(nameOrAddress)) return null;
            var key = nameOrAddress.Trim();
            return Entries.FirstOrDefault(e =>
                string.Equals(e.Address, key, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.Name, key, StringComparison.OrdinalIgnoreCase));
        }

        public bool Remove(string nameOrAddress)
        {
            var entry = Find(nameOrAddress);
            if (entry == null) return false;
            Entries.Remove(entry);
            Save();
            return true;
        }

        public bool Rename(string nameOrAddress, string newName)
        {
            var entry = Find(nameOrAddress);
            if (entry == null || string.IsNullOrWhiteSpace(newName)) return false;
            entry.Name = newName.Trim();
            Save();
            return true;
        }

        /// <summary>列表中的所有地址（用于批量 ping）。</summary>
        public List<string> Addresses()
        {
            return Entries.Where(e => !e.Hidden).Select(e => e.Address).ToList();
        }

        public string ToText()
        {
            if (Entries.Count == 0) return "基岩版服务器列表为空";
            var sb = new StringBuilder();
            sb.AppendLine("基岩版服务器列表（共 " + Entries.Count + " 个）:");
            foreach (var e in Entries)
                sb.AppendLine("  " + e.DisplayName + "  " + e.Address +
                              (e.Hidden ? "  [隐藏]" : "") +
                              (string.IsNullOrEmpty(e.Notes) ? "" : "  " + e.Notes));
            return sb.ToString().TrimEnd();
        }

        private class ServerFile
        {
            [JsonProperty("servers")] public List<BedrockServerEntry> Servers { get; set; }
        }
    }

    /// <summary>服务器列表条目 + 其实时状态（批量 ping 结果）。</summary>
    public class BedrockServerPingResult
    {
        public BedrockServerEntry Server { get; set; }
        public BedrockServerStatus Status { get; set; }

        public string ToText()
        {
            var name = Server != null ? Server.DisplayName : "?";
            return name + "  " + (Status != null ? Status.ToText() : "未查询");
        }
    }
}