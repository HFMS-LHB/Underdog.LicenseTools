using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 独立的“上次验证时间”状态文件。
    /// Windows 使用 DPAPI（当前用户）保护；Linux 当前为普通文件（仅作为普通防范的第二个落点）。
    /// </summary>
    internal static class VerifyStateStore
    {
        private static readonly byte[] Entropy =
            Encoding.UTF8.GetBytes("Underdog.LicenseClient.LastVerify.v1");

        public static long? Load(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var data = File.ReadAllBytes(path);
            if (data.Length == 0)
            {
                throw new InvalidDataException("验证状态文件为空。");
            }

            if (OperatingSystem.IsWindows())
            {
                data = ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
            }

            var text = Encoding.UTF8.GetString(data).Trim();
            if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSeconds)
                || unixSeconds < 0)
            {
                throw new InvalidDataException("验证状态文件格式无效。");
            }

            return unixSeconds;
        }

        public static void Save(string path, long unixSeconds)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var data = Encoding.UTF8.GetBytes(unixSeconds.ToString(CultureInfo.InvariantCulture));
            if (OperatingSystem.IsWindows())
            {
                data = ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
            }

            File.WriteAllBytes(path, data);
        }
    }
}
