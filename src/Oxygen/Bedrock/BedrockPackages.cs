using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Oxygen.Bedrock
{
    /// <summary>
    /// 识别阶段：查询系统里已安装的基岩版 Appx 包，区分旧 UWP 包与新 GDK 包。
    /// 优先用 PowerShell 的 Get-AppxPackage（能拿到 PackageFamilyName / SignatureKind），
    /// 失败时退回扫描 WindowsApps 目录（通常因权限只能拿到部分信息）。
    /// 这里只读取系统信息，不做任何安装或授权操作。
    /// </summary>
    public static class BedrockPackages
    {
        public const string StoreAppUserModelId = "Microsoft.MinecraftUWP_8wekyb3d8bbwe!App";

        private const string QueryScript =
            "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8;" +
            "$r=@(Get-AppxPackage -Name 'Microsoft.Minecraft*' -ErrorAction SilentlyContinue | ForEach-Object {" +
            "[pscustomobject]@{Name=$_.Name;PackageFamilyName=$_.PackageFamilyName;Version=$_.Version.ToString();" +
            "Architecture=$_.Architecture.ToString();InstallLocation=$_.InstallLocation;" +
            "SignatureKind=$_.SignatureKind.ToString();IsDevelopment=[bool]$_.IsDevelopment}});" +
            "ConvertTo-Json -InputObject $r -Depth 4 -Compress";

        /// <summary>检测所有基岩版商店包（UWP / GDK）。</summary>
        public static List<BedrockPackageInfo> Detect()
        {
            var list = new List<BedrockPackageInfo>();
            try
            {
                foreach (var info in QueryAppx())
                    if (!string.IsNullOrEmpty(info.InstallLocation))
                        list.Add(info);
            }
            catch
            {
                // PowerShell 不可用时走目录扫描
            }

            if (list.Count == 0)
                list.AddRange(ScanWindowsApps());

            return Dedupe(list);
        }

        /// <summary>按包名 / 版本号 / 安装目录查找一个包。</summary>
        public static BedrockPackageInfo Find(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            var all = Detect();
            return all.Find(p =>
                    string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.Version, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.PackageFamilyName, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.InstallLocation, key, StringComparison.OrdinalIgnoreCase))
                ?? all.Find(p => p.InstallLocation != null &&
                                 p.InstallLocation.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>把检测结果转换成统一的版本条目（商店版，启动走 UWP 激活）。</summary>
        public static BedrockVersion ToVersion(BedrockPackageInfo info)
        {
            if (info == null) return null;
            return new BedrockVersion
            {
                Id = "store-" + (info.Version ?? "unknown"),
                Version = info.Version ?? "store",
                Type = info.IsDevelopment ? "preview" : "store",
                FromStore = true,
                InstallDirectory = info.InstallLocation,
                PackageKind = info.Kind == BedrockPackageKind.Gdk ? "gdk" : "uwp",
                AppUserModelId = info.AppUserModelId ?? StoreAppUserModelId,
                IsDevelopment = info.IsDevelopment
            };
        }

        /// <summary>由包族名构建 AppUserModelId。</summary>
        public static string BuildAppUserModelId(string packageFamilyName, string entryPoint = "App")
        {
            if (string.IsNullOrEmpty(packageFamilyName)) return null;
            return packageFamilyName + "!" + (string.IsNullOrEmpty(entryPoint) ? "App" : entryPoint);
        }

        /// <summary>
        /// 判定包形态：AppxManifest 里的 TargetDeviceFamily 是 Windows.Universal 视为旧 UWP，
        /// Windows.Desktop / Windows.Xbox 视为新 GDK。清单读不到时按包名启发式判断。
        /// </summary>
        public static BedrockPackageKind Classify(string packageName, string installLocation)
        {
            var manifest = ReadManifestText(installLocation);
            if (!string.IsNullOrEmpty(manifest))
            {
                if (manifest.IndexOf("Windows.Universal", StringComparison.OrdinalIgnoreCase) >= 0)
                    return BedrockPackageKind.Uwp;
                if (manifest.IndexOf("Windows.Desktop", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    manifest.IndexOf("Windows.Xbox", StringComparison.OrdinalIgnoreCase) >= 0)
                    return BedrockPackageKind.Gdk;
            }

            if (string.IsNullOrEmpty(packageName)) return BedrockPackageKind.Unknown;
            if (packageName.IndexOf("MinecraftUWP", StringComparison.OrdinalIgnoreCase) >= 0)
                return BedrockPackageKind.Uwp;
            if (packageName.IndexOf("MinecraftWindows", StringComparison.OrdinalIgnoreCase) >= 0 ||
                packageName.IndexOf("GDK", StringComparison.OrdinalIgnoreCase) >= 0)
                return BedrockPackageKind.Gdk;
            return BedrockPackageKind.Unknown;
        }

        /// <summary>从 AppxManifest 读取启动入口 Id（&lt;Application Id="App"&gt;）。</summary>
        public static string ReadEntryPoint(string installLocation)
        {
            var text = ReadManifestText(installLocation);
            if (string.IsNullOrEmpty(text)) return "App";
            var m = Regex.Match(text, @"<Application[^>]*Id=""([^""]+)""");
            return m.Success ? m.Groups[1].Value : "App";
        }

        internal static string ReadManifestText(string installLocation)
        {
            try
            {
                if (string.IsNullOrEmpty(installLocation)) return null;
                var path = Path.Combine(installLocation, "AppxManifest.xml");
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch
            {
                return null;
            }
        }

        private static List<BedrockPackageInfo> QueryAppx()
        {
            var list = new List<BedrockPackageInfo>();
            if (!Util.IsWindows()) return list;

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + QueryScript + "\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            using (var p = Process.Start(psi))
            {
                if (p == null) return list;
                var output = p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                if (!p.WaitForExit(15000))
                {
                    try { p.Kill(); } catch { }
                    return list;
                }
                if (string.IsNullOrWhiteSpace(output)) return list;

                JToken token;
                try { token = JToken.Parse(output); }
                catch { return list; }

                if (token is JObject) list.Add(ParsePackage((JObject)token));
                else if (token is JArray)
                    foreach (var item in (JArray)token)
                        if (item is JObject)
                        {
                            var info = ParsePackage((JObject)item);
                            if (info != null) list.Add(info);
                        }
            }
            return list;
        }

        private static BedrockPackageInfo ParsePackage(JObject node)
        {
            var name = (string)node["Name"];
            if (string.IsNullOrEmpty(name)) return null;

            var location = (string)node["InstallLocation"];
            var family = (string)node["PackageFamilyName"];
            var kind = Classify(name, location);

            return new BedrockPackageInfo
            {
                Name = name,
                PackageFamilyName = family,
                AppUserModelId = BuildAppUserModelId(family, ReadEntryPoint(location)),
                Version = (string)node["Version"],
                Architecture = (string)node["Architecture"],
                InstallLocation = location,
                SignatureKind = (string)node["SignatureKind"],
                IsDevelopment = node["IsDevelopment"] != null && (bool)node["IsDevelopment"],
                Kind = kind
            };
        }

        private static List<BedrockPackageInfo> ScanWindowsApps()
        {
            var list = new List<BedrockPackageInfo>();
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            if (!Directory.Exists(root)) return list;

            try
            {
                foreach (var dir in Directory.GetDirectories(root, "Microsoft.Minecraft*"))
                {
                    var name = Path.GetFileName(dir).Split('_')[0];
                    var version = BedrockVersionProvider.ReadManifestVersion(dir) ?? VersionFromDirectory(dir);
                    list.Add(new BedrockPackageInfo
                    {
                        Name = name,
                        Version = version,
                        Architecture = Environment.Is64BitOperatingSystem ? "X64" : "X86",
                        InstallLocation = dir,
                        Kind = Classify(name, dir),
                        AppUserModelId = StoreAppUserModelId,
                        IsDevelopment = name.IndexOf("Beta", StringComparison.OrdinalIgnoreCase) >= 0
                    });
                }
            }
            catch (UnauthorizedAccessException)
            {
                // WindowsApps 默认禁止枚举
            }
            return list;
        }

        private static string VersionFromDirectory(string dir)
        {
            var parts = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)).Split('_');
            return parts.Length >= 2 && parts[1].Contains(".") ? parts[1] : null;
        }

        private static List<BedrockPackageInfo> Dedupe(List<BedrockPackageInfo> list)
        {
            var result = new List<BedrockPackageInfo>();
            foreach (var item in list)
            {
                if (result.Exists(p => string.Equals(p.Version, item.Version, StringComparison.OrdinalIgnoreCase) &&
                                       string.Equals(p.Name, item.Name, StringComparison.OrdinalIgnoreCase)))
                    continue;
                result.Add(item);
            }
            return result;
        }
    }
}