using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// v3 机器码（UGM3）与 Base64Url 编码工具。
    ///
    /// 格式：
    /// <code>UGM3.&lt;Base64Url(CanonicalMachineJson)&gt;</code>
    /// </summary>
    internal static class SerialNoFormat
    {
        public const string MachineCodePrefix = "UGM3.";
        public const string LicensePrefix = "UGL3.";

        internal static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = false,
            PropertyNameCaseInsensitive = true,
        };

        /// <summary>用规范顺序生成确定性的 UGM3 机器码。</summary>
        public static string BuildMachineCode(
            IReadOnlyList<HardwareComponentValue> components,
            int requiredMatchCount)
        {
            ArgumentNullException.ThrowIfNull(components);

            var available = components.Where(c => c.IsAvailable).ToList();
            if (available.Count == 0)
            {
                throw new ArgumentException("没有任何可用的硬件项。", nameof(components));
            }

            var resolvedRequired = requiredMatchCount < 0
                ? (available.Count >= 3 ? available.Count - 1 : 0)
                : (requiredMatchCount == 0 || requiredMatchCount >= available.Count ? 0 : requiredMatchCount);

            var orderedMap = new Dictionary<string, string>(available.Count, StringComparer.Ordinal);
            foreach (var descriptor in HardwareComponentCatalog.All)
            {
                var found = available.FirstOrDefault(c => c.Component == descriptor.Component);
                if (found != null && !string.IsNullOrEmpty(found.Value))
                {
                    orderedMap[descriptor.Code] = found.Value;
                }
            }

            if (orderedMap.Count == 0)
            {
                throw new ArgumentException("没有任何有效的硬件项。", nameof(components));
            }

            var machine = new LicenseMachineInfo
            {
                RequiredMatchCount = resolvedRequired,
                Components = orderedMap,
            };

            return EncodeMachineInfo(machine);
        }

        /// <summary>将 <see cref="LicenseMachineInfo"/> 编码为规范的 UGM3 机器码。</summary>
        public static string EncodeMachineInfo(LicenseMachineInfo machine)
        {
            ArgumentNullException.ThrowIfNull(machine);
            var json = JsonSerializer.Serialize(machine, JsonOptions);
            return MachineCodePrefix + Base64UrlEncode(Encoding.UTF8.GetBytes(json));
        }

        /// <summary>解析 UGM3 机器码；未知硬件编码、空值或格式错误均返回 false。</summary>
        public static bool TryParseMachineCode(string? machineCode, out LicenseMachineInfo? machineInfo)
        {
            machineInfo = null;
            if (string.IsNullOrWhiteSpace(machineCode))
            {
                return false;
            }

            var trimmed = machineCode.Trim();
            if (!trimmed.StartsWith(MachineCodePrefix, StringComparison.Ordinal))
            {
                return false;
            }

            var encoded = trimmed[MachineCodePrefix.Length..];
            var bytes = Base64UrlDecode(encoded);
            if (bytes == null || bytes.Length == 0)
            {
                return false;
            }

            try
            {
                var raw = JsonSerializer.Deserialize<LicenseMachineInfo>(bytes, JsonOptions);
                if (raw == null || !ValidateAndNormalizeMachineInfo(raw, out var normalized))
                {
                    return false;
                }

                machineInfo = normalized;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>校验并规范化 <see cref="LicenseMachineInfo"/>（验证全部编码合法且非空）。</summary>
        public static bool ValidateAndNormalizeMachineInfo(
            LicenseMachineInfo? raw,
            out LicenseMachineInfo? normalized)
        {
            normalized = null;
            if (raw == null || raw.Components == null || raw.Components.Count == 0 || raw.RequiredMatchCount < 0)
            {
                return false;
            }

            var validated = new Dictionary<string, string>(raw.Components.Count, StringComparer.Ordinal);
            foreach (var kv in raw.Components)
            {
                if (!HardwareComponentCatalog.TryGetByCode(kv.Key, out var descriptor)
                    || descriptor == null
                    || string.IsNullOrWhiteSpace(kv.Value)
                    || validated.ContainsKey(descriptor.Code))
                {
                    return false;
                }

                validated[descriptor.Code] = kv.Value.Trim();
            }

            var ordered = new Dictionary<string, string>(validated.Count, StringComparer.Ordinal);
            foreach (var descriptor in HardwareComponentCatalog.All)
            {
                if (validated.TryGetValue(descriptor.Code, out var value))
                {
                    ordered[descriptor.Code] = value;
                }
            }

            var required = raw.RequiredMatchCount;
            if (required > ordered.Count)
            {
                required = 0;
            }

            normalized = new LicenseMachineInfo
            {
                RequiredMatchCount = required,
                Components = ordered,
            };
            return true;
        }

        public static string Base64UrlEncode(byte[] bytes)
            => Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

        public static byte[]? Base64UrlDecode(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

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

                return base64.Length == 0 ? null : Convert.FromBase64String(base64);
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
