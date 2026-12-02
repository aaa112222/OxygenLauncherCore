using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Oxygen
{
    public static class Util
    {
        public static string ComputeSha1(Stream s)
        {
            using (var sha = SHA1.Create())
                return ToHex(sha.ComputeHash(s));
        }

        public static string ComputeSha1(byte[] data)
        {
            using (var sha = SHA1.Create())
                return ToHex(sha.ComputeHash(data));
        }

        public static string ComputeSha1(string path)
        {
            using (var fs = File.OpenRead(path))
                return ComputeSha1(fs);
        }

        private static string ToHex(byte[] data)
        {
            var sb = new StringBuilder(data.Length * 2);
            foreach (var b in data) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static void EnsureDirectory(string path)
        {
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
        }

        public static string SafeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (var c in name)
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            return sb.ToString();
        }

        public static bool IsWindows()
        {
            return Environment.OSVersion.Platform == PlatformID.Win32NT;
        }

        public static bool IsMac()
        {
            return Environment.OSVersion.Platform == PlatformID.MacOSX;
        }

        public static string OsName()
        {
            if (IsWindows()) return "windows";
            if (IsMac()) return "osx";
            return "linux";
        }

        public static string OsArch()
        {
            return Environment.Is64BitOperatingSystem ? "64" : "32";
        }

        public static string QuoteArg(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            if (s.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return s;
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        public static string BuildArgs(IEnumerable<string> args)
        {
            return string.Join(" ", args.Select(QuoteArg));
        }
    }
}