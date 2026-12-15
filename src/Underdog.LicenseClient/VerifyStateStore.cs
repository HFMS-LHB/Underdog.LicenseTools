using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 本地防回拨高水位状态数据。
    /// </summary>
    public sealed class VerifyStateData
    {
        /// <summary>状态文件版本号，固定为 3。</summary>
        [JsonPropertyName("ver")]
        public int Ver { get; set; } = 3;

        /// <summary>最近一次已记录的最高 UTC 时间戳（Unix 秒）。</summary>
        [JsonPropertyName("lastSeenUtc")]
        public long LastSeenUtc { get; set; }

        /// <summary>关联的授权唯一标识。</summary>
        [JsonPropertyName("licenseId")]
        public string? LicenseId { get; set; }
    }

    /// <summary>
    /// 独立的“上次验证高水位时间”状态存储（v3）：
    /// Windows 使用 DPAPI（CurrentUser）加密保护；
    /// Linux / 其他平台使用与本机指纹派生的 HMAC-SHA256 防篡改信封，拒绝直接改小文本。
    /// </summary>
    public static class VerifyStateStore
    {
        private static readonly byte[] DpapiEntropy =
            Encoding.UTF8.GetBytes("Underdog.LicenseClient.LastVerify.v3");

        private sealed class SignedEnvelope
        {
            [JsonPropertyName("ver")]
            public int Ver { get; set; } = 3;

            [JsonPropertyName("data")]
            public string Data { get; set; } = string.Empty;

            [JsonPropertyName("mac")]
            public string Mac { get; set; } = string.Empty;
        }

        /// <summary>读取并验证本地防回拨高水位状态；文件不存在返回 null，损坏或被篡改抛出异常。</summary>
        public static VerifyStateData? Load(string path, string? machineSeed = null)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var raw = File.ReadAllBytes(path);
            if (raw.Length == 0)
            {
                throw new InvalidDataException("验证状态文件为空。");
            }

            byte[] payloadBytes;
            if (OperatingSystem.IsWindows())
            {
                payloadBytes = ProtectedData.Unprotect(raw, DpapiEntropy, DataProtectionScope.CurrentUser);
            }
            else
            {
                var envelope = JsonSerializer.Deserialize<SignedEnvelope>(raw, SerialNoFormat.JsonOptions)
                    ?? throw new InvalidDataException("验证状态信封格式无效。");
                if (envelope.Ver != 3 || string.IsNullOrWhiteSpace(envelope.Data) || string.IsNullOrWhiteSpace(envelope.Mac))
                {
                    throw new InvalidDataException("验证状态信封字段缺失。");
                }

                var dataBytes = Convert.FromBase64String(envelope.Data);
                var expectedMac = ComputeHmac(dataBytes, machineSeed);
                var actualMac = Convert.FromHexString(envelope.Mac);
                if (!CryptographicOperations.FixedTimeEquals(expectedMac, actualMac))
                {
                    throw new InvalidDataException("验证状态文件完整性校验失败（疑似被篡改）。");
                }

                payloadBytes = dataBytes;
            }

            var state = JsonSerializer.Deserialize<VerifyStateData>(payloadBytes, SerialNoFormat.JsonOptions)
                ?? throw new InvalidDataException("验证状态内容无效。");
            if (state.Ver != 3 || state.LastSeenUtc < 0)
            {
                throw new InvalidDataException("验证状态版本或时间戳无效。");
            }

            return state;
        }

        /// <summary>原子写入防篡改高水位状态文件。</summary>
        public static void Save(string path, long lastSeenUtc, string? licenseId = null, string? machineSeed = null)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var state = new VerifyStateData
            {
                Ver = 3,
                LastSeenUtc = lastSeenUtc,
                LicenseId = licenseId,
            };

            var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(state, SerialNoFormat.JsonOptions);
            byte[] fileBytes;
            if (OperatingSystem.IsWindows())
            {
                fileBytes = ProtectedData.Protect(payloadBytes, DpapiEntropy, DataProtectionScope.CurrentUser);
            }
            else
            {
                var mac = ComputeHmac(payloadBytes, machineSeed);
                var envelope = new SignedEnvelope
                {
                    Ver = 3,
                    Data = Convert.ToBase64String(payloadBytes),
                    Mac = Convert.ToHexString(mac),
                };
                fileBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, SerialNoFormat.JsonOptions);
            }

            var tempPath = path + ".tmp";
            File.WriteAllBytes(tempPath, fileBytes);
            File.Move(tempPath, path, overwrite: true);
        }

        internal static byte[] ComputeHmac(byte[] data, string? machineSeed)
        {
            var key = SHA256.HashData(
                Encoding.UTF8.GetBytes("Underdog.LicenseClient.StateHmac.v3|" + (machineSeed ?? "default")));
            return HMACSHA256.HashData(key, data);
        }
    }
}
