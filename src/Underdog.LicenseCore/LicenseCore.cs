using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 与平台无关的 v3 授权核心能力，可在 Windows、Linux、Android（MAUI）等环境使用。
    /// 包含 UGM3 机器码解析、UGL3 全载荷 RSA-SHA256 验签、元数据与时间校验、跨端硬件指纹比对。
    /// </summary>
    public static class LicenseCore
    {
        /// <summary>
        /// 读取 UGM3 机器码中记录的硬件组成和值。
        /// </summary>
        public static SerialNoDetail? GetSerialNoDetail(string? serialNo)
        {
            if (!SerialNoFormat.TryParseMachineCode(serialNo, out var machine) || machine == null)
            {
                return null;
            }

            return new SerialNoDetail(
                serialNo!.Trim(),
                machine.ToComponentValues(),
                machine.RequiredMatchCount,
                machine);
        }

        /// <summary>
        /// 解析 UGL3 授权载荷（不验证签名，仅用于预览或发证工具加载）。
        /// 任何业务裁决前必须调用 <see cref="VerifySignatureAndMetadata"/> 或 LicenseClient 的验签方法。
        /// </summary>
        public static bool TryParsePayload(string? licenseToken, out LicensePayload? payload)
        {
            payload = null;
            if (!TrySplitToken(licenseToken, out var payloadB64, out _, out _))
            {
                return false;
            }

            return TryDecodePayload(payloadB64!, out payload);
        }

        /// <summary>
        /// 校验 UGL3 授权的 RSA 全载荷签名、产品/范围以及授权时间，不校验本机硬件。
        /// 适用于发证工具自检，以及服务端对远端设备授权做验签后配合 <see cref="MatchHardware"/> 进行跨端比对。
        /// </summary>
        public static LicenseCheckResult VerifySignatureAndMetadata(
            string? licenseToken,
            string? publicKeyPem,
            LicenseValidationOptions? options = null)
        {
            if (string.IsNullOrWhiteSpace(licenseToken))
            {
                return LicenseCheckResult.Failure(LicenseStatus.InvalidFormat, "授权码不能为空。");
            }

            if (string.IsNullOrWhiteSpace(publicKeyPem))
            {
                return LicenseCheckResult.Failure(LicenseStatus.InvalidSignature, "公钥不能为空。");
            }

            if (!TrySplitToken(licenseToken, out var payloadB64, out var signB64, out var signingInput))
            {
                return LicenseCheckResult.Failure(LicenseStatus.InvalidFormat, "授权码格式无效（需要 UGL3 格式）。");
            }

            var signatureBytes = SerialNoFormat.Base64UrlDecode(signB64);
            if (signatureBytes == null || signatureBytes.Length == 0)
            {
                return LicenseCheckResult.Failure(LicenseStatus.InvalidSignature, "签名编码无效。");
            }

            if (!VerifySignature(signingInput!, signatureBytes, publicKeyPem))
            {
                return LicenseCheckResult.Failure(LicenseStatus.InvalidSignature, "签名验证失败。");
            }

            if (!TryDecodePayload(payloadB64!, out var payload) || payload == null)
            {
                return LicenseCheckResult.Failure(LicenseStatus.InvalidFormat, "授权载荷格式错误或版本不受支持。");
            }

            var effectiveOptions = options ?? new LicenseValidationOptions();
            var productValid = string.IsNullOrWhiteSpace(effectiveOptions.ExpectedProduct)
                || string.Equals(payload.Product, effectiveOptions.ExpectedProduct.Trim(), StringComparison.OrdinalIgnoreCase);
            var scopeValid = string.IsNullOrWhiteSpace(effectiveOptions.ExpectedScope)
                || string.Equals(payload.Scope, effectiveOptions.ExpectedScope.Trim(), StringComparison.OrdinalIgnoreCase);

            var nowUtc = effectiveOptions.ReferenceUtcNow ?? DateTimeOffset.UtcNow;
            var (timeStatus, timeError, remainingDays) = EvaluateTime(payload, nowUtc);
            var timeValid = timeStatus is LicenseStatus.Valid or LicenseStatus.ExpiringSoon;

            LicenseStatus finalStatus;
            var errors = new List<string>();
            if (!productValid)
            {
                finalStatus = LicenseStatus.ProductMismatch;
                errors.Add($"产品标识不匹配（期望 {effectiveOptions.ExpectedProduct}，实际 {payload.Product}）。");
            }
            else if (!scopeValid)
            {
                finalStatus = LicenseStatus.ScopeMismatch;
                errors.Add($"授权范围不匹配（期望 {effectiveOptions.ExpectedScope}，实际 {payload.Scope}）。");
            }
            else
            {
                finalStatus = timeStatus;
            }

            if (timeError != null)
            {
                errors.Add(timeError);
            }

            var machineCode = SerialNoFormat.EncodeMachineInfo(payload.Machine);
            var detail = new SerialNoDetail(
                machineCode,
                payload.Machine.ToComponentValues(),
                payload.Machine.RequiredMatchCount,
                payload.Machine);

            return new LicenseCheckResult
            {
                Status = finalStatus,
                SignatureValid = true,
                ProductValid = productValid,
                ScopeValid = scopeValid,
                TimeValid = timeValid,
                RemainingDays = remainingDays,
                Error = errors.Count == 0 ? null : string.Join(" ", errors),
                Payload = payload,
                SerialNoDetail = detail,
            };
        }

        /// <summary>
        /// 兼容简写方法：调用 <see cref="VerifySignatureAndMetadata"/>。
        /// </summary>
        public static LicenseCheckResult VerifySignatureAndTime(
            string? licenseToken,
            string? publicKeyPem,
            LicenseValidationOptions? options = null)
            => VerifySignatureAndMetadata(licenseToken, publicKeyPem, options);

        /// <summary>
        /// 跨端硬件指纹比对：将授权中绑定的期望硬件指纹与目标机器上报的 UGM3 机器码进行容错比对。
        /// 典型场景：Linux 服务端对 Windows/Linux 上位机上报的机器码和厂商签发的设备授权做集中匹配与验核。
        /// </summary>
        public static (bool HardwareValid, IReadOnlyList<HardwareMatchResult> Matches) MatchHardware(
            LicenseMachineInfo expected,
            LicenseMachineInfo actual)
        {
            ArgumentNullException.ThrowIfNull(expected);
            ArgumentNullException.ThrowIfNull(actual);

            var expectedComponents = expected.ToComponentValues();
            var matches = new List<HardwareMatchResult>(expectedComponents.Count);

            foreach (var exp in expectedComponents)
            {
                HardwareComponentValue act;
                if (actual.Components.TryGetValue(exp.Code, out var actualValue)
                    && !string.IsNullOrWhiteSpace(actualValue))
                {
                    act = HardwareComponentValue.Available(exp.Component, actualValue);
                }
                else
                {
                    act = HardwareComponentValue.Unavailable(exp.Component, "目标机器码未包含该硬件项。");
                }

                matches.Add(new HardwareMatchResult(exp, act));
            }

            var matchedCount = matches.Count(m => m.Matched);
            var valid = expectedComponents.Count > 0 && matchedCount >= expected.EffectiveRequiredMatchCount;
            return (valid, matches);
        }

        /// <summary>
        /// 便捷重载：直接用授权中的 <see cref="LicenseMachineInfo"/> 与目标 UGM3 机器码原文进行比对。
        /// </summary>
        public static (bool HardwareValid, IReadOnlyList<HardwareMatchResult> Matches) MatchHardware(
            LicenseMachineInfo expected,
            string? actualMachineCode)
        {
            if (!SerialNoFormat.TryParseMachineCode(actualMachineCode, out var actual) || actual == null)
            {
                return (false, Array.Empty<HardwareMatchResult>());
            }

            return MatchHardware(expected, actual);
        }

        internal static (LicenseStatus Status, string? Error, int? RemainingDays) EvaluateTime(
            LicensePayload payload,
            DateTimeOffset nowUtc)
        {
            var nowUnix = nowUtc.ToUnixTimeSeconds();
            if (!payload.IsPermanent)
            {
                if (!payload.EndTime.HasValue || payload.EndTime.Value <= payload.StartTime)
                {
                    return (LicenseStatus.InvalidFormat, "授权时间范围无效。", 0);
                }
            }

            if (nowUnix < payload.StartTime)
            {
                return (LicenseStatus.NotStarted, "授权尚未生效。", payload.GetRemainingDays(nowUtc));
            }

            if (payload.IsPermanent)
            {
                return (LicenseStatus.Valid, null, null);
            }

            var endUnix = payload.EndTime!.Value;
            if (nowUnix >= endUnix)
            {
                return (LicenseStatus.Expired, "授权已过期。", 0);
            }

            var remainingDays = payload.GetRemainingDays(nowUtc);
            if (payload.WarnDays > 0 && remainingDays.HasValue && remainingDays.Value <= payload.WarnDays)
            {
                return (LicenseStatus.ExpiringSoon, null, remainingDays);
            }

            return (LicenseStatus.Valid, null, remainingDays);
        }

        internal static bool TrySplitToken(
            string? token,
            out string? payloadB64,
            out string? signB64,
            out string? signingInput)
        {
            payloadB64 = null;
            signB64 = null;
            signingInput = null;

            if (string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            var trimmed = token.Trim();
            if (!trimmed.StartsWith(SerialNoFormat.LicensePrefix, StringComparison.Ordinal))
            {
                return false;
            }

            var parts = trimmed.Split('.');
            if (parts.Length != 3
                || !string.Equals(parts[0], "UGL3", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(parts[1])
                || string.IsNullOrWhiteSpace(parts[2]))
            {
                return false;
            }

            payloadB64 = parts[1];
            signB64 = parts[2];
            signingInput = parts[0] + "." + parts[1];
            return true;
        }

        private static bool TryDecodePayload(string payloadB64, out LicensePayload? payload)
        {
            payload = null;
            var bytes = SerialNoFormat.Base64UrlDecode(payloadB64);
            if (bytes == null || bytes.Length == 0)
            {
                return false;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<LicensePayload>(bytes, SerialNoFormat.JsonOptions);
                if (parsed == null || parsed.Ver != 3)
                {
                    return false;
                }

                if (!SerialNoFormat.ValidateAndNormalizeMachineInfo(parsed.Machine, out var normalizedMachine)
                    || normalizedMachine == null)
                {
                    return false;
                }

                parsed.Machine = normalizedMachine;
                parsed.Product = parsed.Product?.Trim() ?? string.Empty;
                parsed.Scope = string.IsNullOrWhiteSpace(parsed.Scope)
                    ? LicenseScopes.Standalone
                    : parsed.Scope.Trim().ToLowerInvariant();
                parsed.Type = string.IsNullOrWhiteSpace(parsed.Type)
                    ? LicenseTypes.Official
                    : parsed.Type.Trim().ToLowerInvariant();
                parsed.Claims ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                if (parsed.WarnDays < 0)
                {
                    parsed.WarnDays = 0;
                }

                // 验证时间戳不越界
                _ = DateTimeOffset.FromUnixTimeSeconds(parsed.IssuedAt);
                _ = DateTimeOffset.FromUnixTimeSeconds(parsed.StartTime);
                if (parsed.EndTime.HasValue)
                {
                    _ = DateTimeOffset.FromUnixTimeSeconds(parsed.EndTime.Value);
                }

                payload = parsed;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool VerifySignature(string signingInput, byte[] signature, string publicKeyPem)
        {
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportFromPem(publicKeyPem);
                return rsa.VerifyData(
                    Encoding.UTF8.GetBytes(signingInput),
                    signature,
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// 仅校验签名、元数据与时间的授权检查结果，不包含本机硬件比对。
    /// </summary>
    public sealed class LicenseCheckResult
    {
        public LicenseStatus Status { get; init; }

        public bool SignatureValid { get; init; }

        public bool ProductValid { get; init; }

        public bool ScopeValid { get; init; }

        public bool TimeValid { get; init; }

        public bool IsValid => Status is LicenseStatus.Valid or LicenseStatus.ExpiringSoon;

        public bool IsExpiringSoon => Status == LicenseStatus.ExpiringSoon;

        public int? RemainingDays { get; init; }

        public string? Error { get; init; }

        public LicensePayload? Payload { get; init; }

        public SerialNoDetail? SerialNoDetail { get; init; }

        public DateTimeOffset? StartTime => Payload?.StartTimeUtc;

        public DateTimeOffset? EndTime => Payload?.EndTimeUtc;

        public string ToDisplayString()
        {
            var builder = new StringBuilder();
            builder.AppendLine(IsValid ? "授权结果: 有效（签名/时间）" : "授权结果: 无效");
            if (!string.IsNullOrEmpty(Error))
            {
                builder.AppendLine("原因: " + Error);
            }

            builder.AppendLine($"签名: {(SignatureValid ? "通过" : "未通过")}");

            if (Payload != null)
            {
                builder.AppendLine($"产品: {(string.IsNullOrWhiteSpace(Payload.Product) ? "(未限制)" : Payload.Product)}  范围: {Payload.Scope}  类型: {(Payload.Type == LicenseTypes.Trial ? "试用" : "正式")}");
                if (!string.IsNullOrWhiteSpace(Payload.Customer))
                {
                    builder.AppendLine($"客户: {Payload.Customer}");
                }

                if (Payload.IsPermanent)
                {
                    builder.AppendLine($"授权时间: {FormatTime(Payload.StartTimeUtc)} ~ 永久有效");
                }
                else if (Payload.EndTimeUtc.HasValue)
                {
                    var remain = RemainingDays.HasValue ? $"（剩余 {RemainingDays.Value} 天）" : string.Empty;
                    builder.AppendLine($"授权时间: {FormatTime(Payload.StartTimeUtc)} ~ {FormatTime(Payload.EndTimeUtc.Value)}{remain}");
                }

                if (Payload.Claims.Count > 0)
                {
                    builder.AppendLine("扩展字段: " + string.Join(", ", Payload.Claims.Select(kv => $"{kv.Key}={kv.Value}")));
                }
            }

            if (SerialNoDetail != null)
            {
                builder.AppendLine(SerialNoDetail.ToDisplayString());
            }

            builder.AppendLine("说明: 这里只校验签名、元数据与时间；硬件绑定需要在目标机器或跨端比对中验证。");
            return builder.ToString().TrimEnd();
        }

        internal static LicenseCheckResult Failure(LicenseStatus status, string error)
            => new()
            {
                Status = status,
                SignatureValid = false,
                ProductValid = false,
                ScopeValid = false,
                TimeValid = false,
                Error = error,
            };

        private static string FormatTime(DateTimeOffset value)
            => value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz");
    }
}
