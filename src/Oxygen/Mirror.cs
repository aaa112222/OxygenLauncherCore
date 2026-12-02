using System.Collections.Generic;

namespace Oxygen
{
    /// <summary>
    /// 镜像源：把官方下载地址重写到镜像地址，用于加速"游戏本体/资源/库"下载。
    /// </summary>
    public class Mirror
    {
        public string Name { get; set; }
        public Dictionary<string, string> PrefixMap { get; set; }

        public Mirror()
        {
            PrefixMap = new Dictionary<string, string>();
        }

        public string Rewrite(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            string bestKey = null;
            foreach (var kv in PrefixMap)
            {
                if (url.StartsWith(kv.Key, System.StringComparison.OrdinalIgnoreCase)
                    && (bestKey == null || kv.Key.Length > bestKey.Length))
                    bestKey = kv.Key;
            }
            if (bestKey == null) return url;
            return PrefixMap[bestKey] + url.Substring(bestKey.Length);
        }

        public static Mirror Official()
        {
            return new Mirror { Name = "official" };
        }

        /// <summary>BMCLAPI 镜像（bangbang93），覆盖 Mojang 与常见 Maven 源。</summary>
        public static Mirror Bmclapi()
        {
            var m = new Mirror { Name = "bmclapi" };
            m.PrefixMap["https://launchermeta.mojang.com"] = "https://bmclapi2.bangbang93.com";
            m.PrefixMap["http://launchermeta.mojang.com"] = "https://bmclapi2.bangbang93.com";
            m.PrefixMap["https://launcher.mojang.com"] = "https://bmclapi2.bangbang93.com";
            m.PrefixMap["http://launcher.mojang.com"] = "https://bmclapi2.bangbang93.com";
            m.PrefixMap["https://piston-meta.mojang.com"] = "https://bmclapi2.bangbang93.com";
            m.PrefixMap["https://piston-data.mojang.com"] = "https://bmclapi2.bangbang93.com";
            m.PrefixMap["https://libraries.minecraft.net"] = "https://bmclapi2.bangbang93.com/maven";
            m.PrefixMap["https://resources.download.minecraft.net"] = "https://bmclapi2.bangbang93.com/assets";
            m.PrefixMap["https://maven.fabricmc.net"] = "https://bmclapi2.bangbang93.com/maven";
            m.PrefixMap["https://maven.minecraftforge.net"] = "https://bmclapi2.bangbang93.com/maven";
            m.PrefixMap["https://maven.neoforged.net/releases"] = "https://bmclapi2.bangbang93.com/maven";
            return m;
        }

        public static Mirror FromName(string name)
        {
            switch ((name ?? "").ToLowerInvariant())
            {
                case "bmclapi":
                case "bmcl":
                    return Bmclapi();
                case "official":
                case "mojang":
                default:
                    return Official();
            }
        }
    }
}