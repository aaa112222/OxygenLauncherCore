using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Oxygen.Servers
{
    /// <summary>服务器列表条目（对应 servers.dat 中的一个 Compound）。</summary>
    public class ServerEntry
    {
        /// <summary>显示名称（未命名时等于 Ip）。</summary>
        public string Name { get; set; }

        /// <summary>服务器地址，可带端口（host:port）。</summary>
        public string Ip { get; set; }

        /// <summary>图标 data URI（data:image/png;base64,...），可为空。</summary>
        public string Icon { get; set; }

        /// <summary>是否接受资源包（acceptTextures=1）。</summary>
        public bool AcceptTextures { get; set; }

        /// <summary>是否在列表中隐藏（hidden=1）。</summary>
        public bool Hidden { get; set; }

        public ServerEntry() { }

        public ServerEntry(string name, string ip)
        {
            Name = name;
            Ip = ip;
        }

        public override string ToString()
        {
            return Name + "  (" + Ip + ")";
        }
    }

    /// <summary>
    /// servers.dat 读写（未压缩 NBT）：&lt;gameDir&gt;/servers.dat。
    /// 与 Minecraft 原版格式完全兼容，用户无需进游戏即可增删服务器。
    /// </summary>
    public class ServerList
    {
        public const string FileName = "servers.dat";
        private const string ServersKey = "servers";

        private readonly string _path;

        public ServerList(string gameDir)
        {
            _path = System.IO.Path.Combine(gameDir ?? "", FileName);
        }

        public string Path { get { return _path; } }

        public List<ServerEntry> Entries { get; private set; } = new List<ServerEntry>();

        /// <summary>读取服务器列表；文件不存在或损坏时返回空列表（不抛异常）。</summary>
        public static ServerList Load(string gameDir)
        {
            var list = new ServerList(gameDir);
            list.Reload();
            return list;
        }

        public void Reload()
        {
            Entries = new List<ServerEntry>();
            if (!File.Exists(_path)) return;
            try
            {
                var root = NbtFile.ReadRaw(_path);
                var servers = root.GetList(ServersKey);
                if (servers == null) return;
                foreach (var tag in servers.Items)
                {
                    var compound = tag as NbtCompound;
                    if (compound == null) continue;
                    var entry = new ServerEntry
                    {
                        Name = compound.GetString("name"),
                        Ip = compound.GetString("ip"),
                        Icon = compound.GetString("icon"),
                        AcceptTextures = compound.GetByte("acceptTextures") != 0,
                        Hidden = compound.GetByte("hidden") != 0
                    };
                    if (string.IsNullOrEmpty(entry.Ip)) continue;
                    if (string.IsNullOrEmpty(entry.Name)) entry.Name = entry.Ip;
                    Entries.Add(entry);
                }
            }
            catch
            {
                Entries = new List<ServerEntry>();
            }
        }

        /// <summary>写回 servers.dat（保持原版 NBT 结构）。</summary>
        public void Save()
        {
            var root = new NbtCompound();
            var servers = new NbtList { ElementType = NbtType.Compound };
            foreach (var entry in Entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Ip)) continue;
                var c = new NbtCompound();
                c.SetString("name", string.IsNullOrWhiteSpace(entry.Name) ? entry.Ip : entry.Name);
                c.SetString("ip", entry.Ip);
                if (!string.IsNullOrEmpty(entry.Icon)) c.SetString("icon", entry.Icon);
                c.SetByte("acceptTextures", (sbyte)(entry.AcceptTextures ? 1 : 0));
                if (entry.Hidden) c.SetByte("hidden", 1);
                servers.Add(c);
            }
            root.SetList(ServersKey, servers);
            NbtFile.WriteRaw(_path, "", root);
        }

        /// <summary>添加服务器；地址重复时更新名称与图标。</summary>
        public ServerEntry Add(string name, string ip, bool acceptTextures = false)
        {
            if (string.IsNullOrWhiteSpace(ip)) throw new ArgumentException("服务器地址不能为空", nameof(ip));
            var existing = Find(ip);
            if (existing != null)
            {
                if (!string.IsNullOrWhiteSpace(name)) existing.Name = name;
                existing.AcceptTextures = acceptTextures;
                Save();
                return existing;
            }

            var entry = new ServerEntry(string.IsNullOrWhiteSpace(name) ? ip.Trim() : name.Trim(), ip.Trim())
            {
                AcceptTextures = acceptTextures
            };
            Entries.Add(entry);
            Save();
            return entry;
        }

        /// <summary>按地址（或名称）查找。</summary>
        public ServerEntry Find(string nameOrIp)
        {
            if (string.IsNullOrWhiteSpace(nameOrIp)) return null;
            var key = nameOrIp.Trim();
            return Entries.FirstOrDefault(e =>
                string.Equals(e.Ip, key, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.Name, key, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>删除服务器；返回是否删除成功。</summary>
        public bool Remove(string nameOrIp)
        {
            var entry = Find(nameOrIp);
            if (entry == null) return false;
            Entries.Remove(entry);
            Save();
            return true;
        }

        /// <summary>重命名服务器。</summary>
        public bool Rename(string nameOrIp, string newName)
        {
            var entry = Find(nameOrIp);
            if (entry == null || string.IsNullOrWhiteSpace(newName)) return false;
            entry.Name = newName.Trim();
            Save();
            return true;
        }

        /// <summary>更新图标（data URI）。</summary>
        public bool SetIcon(string nameOrIp, string iconDataUri)
        {
            var entry = Find(nameOrIp);
            if (entry == null) return false;
            entry.Icon = iconDataUri;
            Save();
            return true;
        }

        public string ToText()
        {
            if (Entries.Count == 0) return "服务器列表为空";
            var sb = new StringBuilder();
            sb.AppendLine("服务器列表（共 " + Entries.Count + " 个）:");
            foreach (var e in Entries)
                sb.AppendLine("  " + e.Name + "  " + e.Ip +
                              (e.Hidden ? "  [隐藏]" : "") +
                              (e.AcceptTextures ? "  [接受资源包]" : "") +
                              (string.IsNullOrEmpty(e.Icon) ? "" : "  [有图标]"));
            return sb.ToString().TrimEnd();
        }
    }
}