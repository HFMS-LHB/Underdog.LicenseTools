using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

using NETCore.Encrypt;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 机器码中加密载荷的格式。
    ///
    /// 格式：
    /// <code>UGL2|RequiredMatchCount|CODE1,CODE2,...|Base64Url(Value1),Base64Url(Value2),...</code>
    ///
    /// 机器码记录了本次实际参与生成的硬件项及其值，校验时不再依赖
    /// <see cref="HardwareOptions.Default"/>，修改默认组合也不会影响旧授权。
    /// </summary>
    internal static class SerialNoFormat
    {
        /// <summary>载荷前缀，同时作为格式版本标识。</summary>
        public const string PayloadPrefix = "UGL2|";

        /// <summary>用固定顺序和 Base64Url 编码生成机器码载荷。</summary>
        public static string BuildPayload(
            IReadOnlyList<HardwareComponentValue> components,
            int requiredMatchCount)
        {
            ArgumentNullException.ThrowIfNull(components);

            var available = components.Where(c => c.IsAvailable).ToList();
            if (available.Count == 0)
            {
                throw new ArgumentException("没有任何可用的硬件项。", nameof(components));
            }

            // 0 表示“全部一致”；要求数不小于项目数时也归一到 0。
            var required = requiredMatchCount <= 0 || requiredMatchCount >= available.Count
                ? 0
                : requiredMatchCount;

            var codes = available.Select(c => c.Code);
            var values = available.Select(c => Base64UrlEncode(c.Value!));
            return string.Concat(
                PayloadPrefix,
                required.ToString(CultureInfo.InvariantCulture),
                "|",
                string.Join(",", codes),
                "|",
                string.Join(",", values));
        }

        /// <summary>解析机器码载荷。未知编码、重复编码、长度不一致都视为无效。</summary>
        public static bool TryParsePayload(string payload, out SerialNoPayload? result)
        {
            result = null;
            if (string.IsNullOrEmpty(payload) || !payload.StartsWith(PayloadPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            var parts = payload.Split('|');
            if (parts.Length != 4)
            {
                return false;
            }

            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var required)
                || required < 0)
            {
                return false;
            }

            var codes = parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries);
            var values = parts[3].Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (codes.Length == 0 || codes.Length != values.Length)
            {
                return false;
            }

            var components = new List<HardwareComponentValue>(codes.Length);
            var seen = new HashSet<HardwareComponent>();
            for (var i = 0; i < codes.Length; i++)
            {
                if (!HardwareComponentCatalog.TryGetByCode(codes[i], out var descriptor)
                    || descriptor == null
                    || !seen.Add(descriptor.Component))
                {
                    return false;
                }

                var decoded = Base64UrlDecode(values[i]);
                if (string.IsNullOrEmpty(decoded))
                {
                    return false;
                }

                components.Add(HardwareComponentValue.Available(descriptor.Component, decoded));
            }

            // 要求数超过实际项数时按“全部一致”处理，避免被篡改的载荷放宽校验。
            if (required > components.Count)
            {
                required = 0;
            }

            result = new SerialNoPayload(components, required);
            return true;
        }

        /// <summary>
        /// 由载荷推导 AES Key/IV。这样同一硬件 + 同一硬件组合总是得到相同的机器码，
        /// 不会出现“重启后机器码字符串变了”的现象。
        ///
        /// AES Key 本来就随机器码一起下发，因此这里的确定性不会降低原有安全强度。
        /// </summary>
        public static (string Key, string Iv) DeriveKey(string payload)
        {
            var hash = SHA256.HashData(
                Encoding.UTF8.GetBytes("Underdog.LicenseClient.SN.v2|" + payload));
            var hex = Convert.ToHexString(hash);
            return (hex[..32], hex[32..48]);
        }

        /// <summary>把明文载荷封装为“AES Key + AES IV + 长度 + 密文”的机器码。</summary>
        public static string BuildSerialNo(string payload, string key, string iv)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(key);
            ArgumentNullException.ThrowIfNull(iv);

            var keyBytes = Encoding.UTF8.GetBytes(key);
            var ivBytes = Encoding.UTF8.GetBytes(iv);
            if (keyBytes.Length != 32)
            {
                throw new ArgumentException("AES Key 必须是 32 字节。", nameof(key));
            }

            if (ivBytes.Length != 16)
            {
                throw new ArgumentException("AES IV 必须是 16 字节。", nameof(iv));
            }

            var encrypted = Convert.FromBase64String(EncryptProvider.AESEncrypt(payload, key, iv));
            if (encrypted.Length > short.MaxValue)
            {
                throw new InvalidOperationException("硬件信息过长，无法写入机器码。");
            }

            var dataLength = BitConverter.GetBytes(Convert.ToInt16(encrypted.Length));
            var result = new byte[50 + encrypted.Length];
            Buffer.BlockCopy(keyBytes, 0, result, 0, keyBytes.Length);
            Buffer.BlockCopy(ivBytes, 0, result, 32, ivBytes.Length);
            Buffer.BlockCopy(dataLength, 0, result, 48, dataLength.Length);
            Buffer.BlockCopy(encrypted, 0, result, 50, encrypted.Length);
            return Convert.ToBase64String(result);
        }

        /// <summary>解析机器码结构并解密载荷；格式不正确时返回 null。</summary>
        public static SerialNoParts? TryParseSerialNo(string serialNo)
        {
            try
            {
                var raw = Convert.FromBase64String(serialNo);
                if (raw.Length < 50)
                {
                    return null;
                }

                var dataLength = BitConverter.ToInt16(raw, 48);
                if (dataLength <= 0 || 50 + dataLength > raw.Length)
                {
                    return null;
                }

                var key = Encoding.UTF8.GetString(raw, 0, 32);
                var iv = Encoding.UTF8.GetString(raw, 32, 16);
                var encrypted = new byte[dataLength];
                Buffer.BlockCopy(raw, 50, encrypted, 0, dataLength);
                var payload = EncryptProvider.AESDecrypt(Convert.ToBase64String(encrypted), key, iv);
                return new SerialNoParts(key, iv, payload);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string Base64UrlEncode(string value)
            => Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

        private static string? Base64UrlDecode(string value)
        {
            try
            {
                var base64 = value.Replace('-', '+').Replace('_', '/');
                base64 = (base64.Length % 4) switch
                {
                    0 => base64,
                    2 => base64 + "==",
                    3 => base64 + "=",
                    _ => string.Empty,
                };

                return base64.Length == 0
                    ? null
                    : Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }

    internal sealed class SerialNoParts
    {
        public SerialNoParts(string key, string iv, string payload)
        {
            Key = key;
            Iv = iv;
            Payload = payload;
        }

        public string Key { get; }

        public string Iv { get; }

        /// <summary>解密后的明文载荷（UGL2 格式）。</summary>
        public string Payload { get; }
    }

    internal sealed class SerialNoPayload
    {
        public SerialNoPayload(IReadOnlyList<HardwareComponentValue> components, int requiredMatchCount)
        {
            Components = components;
            RequiredMatchCount = requiredMatchCount;
        }

        public IReadOnlyList<HardwareComponentValue> Components { get; }

        /// <summary>0 表示要求全部一致。</summary>
        public int RequiredMatchCount { get; }

        public int EffectiveRequiredMatchCount
            => RequiredMatchCount <= 0 ? Components.Count : Math.Min(RequiredMatchCount, Components.Count);
    }
}
