using System;
using System.Collections.Generic;

namespace Oxygen.Bedrock
{
    /// <summary>
    /// 核心内置的基岩版清单与分发地址。
    /// 全部由核心自己提供，用户不需要配置任何地址；配置项只是覆盖手段，不是使用前提。
    /// 远程清单由本仓库维护（更新核心即可更新清单），拉不到时使用内置清单，再退到本机已装版本。
    /// </summary>
    public static class BedrockManifestDefaults
    {
        /// <summary>核心维护的远程清单候选（随仓库发布更新，无需用户填写）。</summary>
        public static readonly string[] RemoteManifestUrls =
        {
            "https://raw.githubusercontent.com/aaa112222/OxygenLauncherCore/main/bedrock-manifest.json"
        };

        /// <summary>
        /// 内置清单（编译进程序集）：远程不可用且没有本地缓存时使用，
        /// 保证任何网络环境下都能列出核心已知的基岩版版本。
        /// 只提供版本信息，安装包来源由 install-package / install-url / 商店检测提供。
        /// </summary>
        public const string BuiltinManifestJson = @"{
  ""latestRelease"": ""1.21.50.07"",
  ""versions"": [
    { ""id"": ""1.21.50.07"", ""version"": ""1.21.50.07"", ""type"": ""release"" },
    { ""id"": ""1.21.44.01"", ""version"": ""1.21.44.01"", ""type"": ""release"" },
    { ""id"": ""1.21.31.04"", ""version"": ""1.21.31.04"", ""type"": ""release"" },
    { ""id"": ""1.21.20.03"", ""version"": ""1.21.20.03"", ""type"": ""release"" },
    { ""id"": ""1.21.0.03"", ""version"": ""1.21.0.03"", ""type"": ""release"" },
    { ""id"": ""1.20.81.01"", ""version"": ""1.20.81.01"", ""type"": ""release"" },
    { ""id"": ""1.20.73.01"", ""version"": ""1.20.73.01"", ""type"": ""release"" },
    { ""id"": ""1.20.62.02"", ""version"": ""1.20.62.02"", ""type"": ""release"" },
    { ""id"": ""1.20.51.01"", ""version"": ""1.20.51.01"", ""type"": ""release"" },
    { ""id"": ""1.20.41.02"", ""version"": ""1.20.41.02"", ""type"": ""release"" },
    { ""id"": ""1.20.32.03"", ""version"": ""1.20.32.03"", ""type"": ""release"" },
    { ""id"": ""1.20.15.01"", ""version"": ""1.20.15.01"", ""type"": ""release"" },
    { ""id"": ""1.20.1.02"", ""version"": ""1.20.1.02"", ""type"": ""release"" },
    { ""id"": ""1.19.63.01"", ""version"": ""1.19.63.01"", ""type"": ""release"" },
    { ""id"": ""1.19.51.02"", ""version"": ""1.19.51.02"", ""type"": ""release"" }
  ]
}";

        /// <summary>lip（LeviLamina 包管理器）内置下载候选，按架构依次尝试。</summary>
        public static readonly string[] LipUrls =
        {
            "https://github.com/LiteLDev/lip/releases/latest/download/lip-windows-x86_64.zip",
            "https://github.com/LiteLDev/lip/releases/latest/download/lip-windows-arm64.zip"
        };

        /// <summary>LeviLamina 的 lip 包标识。</summary>
        public const string LeviLaminaPackage = "github.com/LiteLDev/LeviLamina";

        /// <summary>BLoader 的 lip 包标识（通过 lip 安装，无需用户提供下载地址）。</summary>
        public const string BLoaderPackage = "github.com/LiteLDev/BLoader";

        /// <summary>BLoader 内置 zip 候选（lip 不可用时兜底）。</summary>
        public static readonly string[] BLoaderUrls = new string[0];

        public static BedrockVersionManifest ParseBuiltin()
        {
            try
            {
                return BedrockVersionManifest.Parse(BuiltinManifestJson);
            }
            catch
            {
                return new BedrockVersionManifest();
            }
        }
    }
}