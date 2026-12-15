using System;
using System.Collections.Generic;
using System.Linq;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 离线授权客户端 API（v3）：生成 UGM3 机器码、校验 UGL3 全载荷 RSA 授权、维护防篡改高水位时间。
    /// 支持单机软件一键集成（<see cref="VerifyAndTrack"/>）及 C/S 服务端/上位机自定义校验。
    /// </summary>
    public class LicenseClient
    {
        /// <summary>
        /// 按当前操作系统推荐默认配置生成 UGM3 机器码（含 N-1 容错与 Linux 宿主机挂载前缀环境变量支持）。
        /// </summary>
        /// <returns>UGM3 机器码；生成失败时返回空字符串。</returns>
        public static string GenSerialNo()
            => GenSerialNo(HardwareOptions.PlatformDefault);

        /// <summary>
        /// 根据本机硬件和指定选项生成 UGM3 机器码。
        /// </summary>
        public static string GenSerialNo(HardwareOptions options)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(options);
                return GenSerialNoCore(options, new HardwareCollector(options.HostRootPath));
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        internal static string GenSerialNoCore(HardwareOptions options, HardwareCollector collector)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(collector);

            var collected = collector.Collect(options);
            var available = collected.Where(c => c.IsAvailable).ToList();
            if (available.Count == 0)
            {
                throw new InvalidOperationException("没有采集到任何有效硬件。");
            }

            var resolvedRequired = options.ResolveRequiredMatchCount(available.Count);
            return SerialNoFormat.BuildMachineCode(available, resolvedRequired);
        }

        /// <summary>
        /// 读取 UGM3 机器码中记录的硬件组成和值。
        /// </summary>
        public static SerialNoDetail? GetSerialNoDetail(string? serialNo)
            => LicenseCore.GetSerialNoDetail(serialNo);

        /// <summary>
        /// 采集本机硬件信息，用于在界面上展示每项当前值和可用性。
        /// </summary>
        public static IReadOnlyList<HardwareComponentValue> GetMachineInfo(HardwareOptions? options = null)
        {
            try
            {
                var effective = options ?? HardwareOptions.PlatformDefault;
                return new HardwareCollector(effective.HostRootPath).Collect(effective);
            }
            catch (Exception)
            {
                return Array.Empty<HardwareComponentValue>();
            }
        }

        /// <summary>
        /// 校验授权码是否有效（签名 + 产品/范围 + 本机硬件 + 时间）。
        /// </summary>
        public static bool VerifyLicense(
            string? licenseToken,
            string? publicKeyPem,
            LicenseValidationOptions? options = null)
            => VerifyLicenseDetail(licenseToken, publicKeyPem, options).IsValid;

        /// <summary>
        /// 校验授权码并返回详细结果（签名、产品/范围、逐项硬件比对、有效期与预警天数）。
        /// </summary>
        public static LicenseVerificationResult VerifyLicenseDetail(
            string? licenseToken,
            string? publicKeyPem,
            LicenseValidationOptions? options = null)
        {
            try
            {
                var provider = ResolvePlatformProvider(options?.HostRootPath);
                if (provider == null)
                {
                    return LicenseVerificationResult.Invalid(
                        LicenseStatus.InvalidFormat,
                        "当前平台不支持授权校验（仅支持 Windows / Linux）。");
                }

                return VerifyLicenseDetailCore(licenseToken, publicKeyPem, provider, options);
            }
            catch (Exception)
            {
                return LicenseVerificationResult.Invalid(LicenseStatus.InvalidFormat, "授权文件格式错误。");
            }
        }

        /// <summary>
        /// 单机软件及离线终端推荐入口：完整校验授权（不改写 .lic），并在独立防篡改状态文件中检查和推进高水位时间。
        /// 默认容忍 10 分钟（600 秒）正常校时回拨抖动。
        /// </summary>
        public static LicenseVerificationResult VerifyAndTrack(
            string? licenseToken,
            string? publicKeyPem,
            string statePath,
            LicenseValidationOptions? options = null)
        {
            var provider = ResolvePlatformProvider(options?.HostRootPath);
            if (provider == null)
            {
                return LicenseVerificationResult.Invalid(
                    LicenseStatus.InvalidFormat,
                    "当前平台不支持授权校验（仅支持 Windows / Linux）。");
            }

            return VerifyAndTrackCore(licenseToken, publicKeyPem, statePath, provider, options);
        }

        internal static LicenseVerificationResult VerifyAndTrackCore(
            string? licenseToken,
            string? publicKeyPem,
            string statePath,
            IHardwareValueProvider provider,
            LicenseValidationOptions? options = null)
        {
            if (string.IsNullOrWhiteSpace(statePath))
            {
                return LicenseVerificationResult.Invalid(LicenseStatus.StateCorrupted, "授权状态文件路径不能为空。");
            }

            var effectiveOptions = options ?? new LicenseValidationOptions();
            var result = VerifyLicenseDetailCore(licenseToken, publicKeyPem, provider, effectiveOptions);
            if (!result.IsValid || result.Payload == null)
            {
                return result;
            }

            var nowUtc = effectiveOptions.ReferenceUtcNow ?? DateTimeOffset.UtcNow;
            var nowUnix = nowUtc.ToUnixTimeSeconds();
            var tolerance = Math.Max(0, effectiveOptions.ClockRollbackToleranceSeconds);
            var machineSeed = BuildMachineSeed(result.Payload.Machine);

            VerifyStateData? state;
            try
            {
                state = VerifyStateStore.Load(statePath, machineSeed);
            }
            catch (Exception ex)
            {
                return new LicenseVerificationResult(
                    LicenseStatus.StateCorrupted,
                    "授权状态文件损坏或被篡改：" + ex.Message,
                    signatureValid: result.SignatureValid,
                    productValid: result.ProductValid,
                    scopeValid: result.ScopeValid,
                    hardwareValid: result.HardwareValid,
                    timeValid: false,
                    clockRollbackDetected: false,
                    remainingDays: result.RemainingDays,
                    payload: result.Payload,
                    serialNo: result.SerialNo,
                    hardwareMatches: result.HardwareMatches,
                    lastVerifyTime: null);
            }

            if (state != null && nowUnix < state.LastSeenUtc - tolerance)
            {
                var lastTime = DateTimeOffset.FromUnixTimeSeconds(state.LastSeenUtc);
                return new LicenseVerificationResult(
                    LicenseStatus.ClockRollback,
                    $"检测到系统时间明显回拨（当前 {nowUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}，高水位 {lastTime.ToLocalTime():yyyy-MM-dd HH:mm:ss}）。",
                    signatureValid: result.SignatureValid,
                    productValid: result.ProductValid,
                    scopeValid: result.ScopeValid,
                    hardwareValid: result.HardwareValid,
                    timeValid: false,
                    clockRollbackDetected: true,
                    remainingDays: result.RemainingDays,
                    payload: result.Payload,
                    serialNo: result.SerialNo,
                    hardwareMatches: result.HardwareMatches,
                    lastVerifyTime: lastTime);
            }

            var nextHighWaterMark = state != null ? Math.Max(state.LastSeenUtc, nowUnix) : nowUnix;
            try
            {
                if (state == null || nextHighWaterMark > state.LastSeenUtc
                    || !string.Equals(state.LicenseId, result.Payload.LicenseId, StringComparison.Ordinal))
                {
                    VerifyStateStore.Save(statePath, nextHighWaterMark, result.Payload.LicenseId, machineSeed);
                }
            }
            catch (Exception ex)
            {
                return new LicenseVerificationResult(
                    LicenseStatus.StateCorrupted,
                    "无法写入授权状态文件：" + ex.Message,
                    signatureValid: result.SignatureValid,
                    productValid: result.ProductValid,
                    scopeValid: result.ScopeValid,
                    hardwareValid: result.HardwareValid,
                    timeValid: false,
                    clockRollbackDetected: false,
                    remainingDays: result.RemainingDays,
                    payload: result.Payload,
                    serialNo: result.SerialNo,
                    hardwareMatches: result.HardwareMatches,
                    lastVerifyTime: state != null ? DateTimeOffset.FromUnixTimeSeconds(state.LastSeenUtc) : null);
            }

            return new LicenseVerificationResult(
                result.Status,
                result.Error,
                signatureValid: result.SignatureValid,
                productValid: result.ProductValid,
                scopeValid: result.ScopeValid,
                hardwareValid: result.HardwareValid,
                timeValid: result.TimeValid,
                clockRollbackDetected: false,
                remainingDays: result.RemainingDays,
                payload: result.Payload,
                serialNo: result.SerialNo,
                hardwareMatches: result.HardwareMatches,
                lastVerifyTime: DateTimeOffset.FromUnixTimeSeconds(nextHighWaterMark));
        }

        internal static LicenseVerificationResult VerifyLicenseDetailCore(
            string? licenseToken,
            string? publicKeyPem,
            IHardwareValueProvider provider,
            LicenseValidationOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(provider);

            var check = LicenseCore.VerifySignatureAndMetadata(licenseToken, publicKeyPem, options);
            if (!check.SignatureValid || check.Payload == null)
            {
                return LicenseVerificationResult.Invalid(
                    check.Status,
                    check.Error ?? "授权验签失败。");
            }

            var payload = check.Payload;
            var expectedComponents = payload.Machine.ToComponentValues();
            var matches = new List<HardwareMatchResult>(expectedComponents.Count);
            foreach (var expected in expectedComponents)
            {
                var actual = provider.Read(expected.Component);
                matches.Add(new HardwareMatchResult(expected, actual));
            }

            var matchedCount = matches.Count(m => m.Matched);
            var hardwareValid = expectedComponents.Count > 0
                && matchedCount >= payload.Machine.EffectiveRequiredMatchCount;

            LicenseStatus finalStatus;
            var errors = new List<string>();
            if (!check.ProductValid)
            {
                finalStatus = LicenseStatus.ProductMismatch;
                if (!string.IsNullOrEmpty(check.Error)) errors.Add(check.Error);
            }
            else if (!check.ScopeValid)
            {
                finalStatus = LicenseStatus.ScopeMismatch;
                if (!string.IsNullOrEmpty(check.Error)) errors.Add(check.Error);
            }
            else if (!hardwareValid)
            {
                finalStatus = LicenseStatus.HardwareMismatch;
                errors.Add("硬件信息不匹配。");
                if (!check.TimeValid && !string.IsNullOrEmpty(check.Error))
                {
                    errors.Add(check.Error);
                }
            }
            else
            {
                finalStatus = check.Status;
                if (!string.IsNullOrEmpty(check.Error))
                {
                    errors.Add(check.Error);
                }
            }

            return new LicenseVerificationResult(
                finalStatus,
                errors.Count == 0 ? null : string.Join(" ", errors),
                signatureValid: true,
                productValid: check.ProductValid,
                scopeValid: check.ScopeValid,
                hardwareValid: hardwareValid,
                timeValid: check.TimeValid,
                clockRollbackDetected: false,
                remainingDays: check.RemainingDays,
                payload: payload,
                serialNo: check.SerialNoDetail?.SerialNo,
                hardwareMatches: matches,
                lastVerifyTime: null);
        }

        private static IHardwareValueProvider? ResolvePlatformProvider(string? hostRootPath)
        {
            if (OperatingSystem.IsWindows())
            {
                return WmiHardwareProvider.Instance;
            }

            if (OperatingSystem.IsLinux())
            {
                return LinuxHardwareProvider.CreateForRoot(hostRootPath);
            }

            return null;
        }

        private static string BuildMachineSeed(LicenseMachineInfo machine)
        {
            if (machine.Components.TryGetValue("MG", out var mg) && !string.IsNullOrWhiteSpace(mg))
            {
                return "MG:" + mg;
            }

            if (machine.Components.TryGetValue("UUID", out var uuid) && !string.IsNullOrWhiteSpace(uuid))
            {
                return "UUID:" + uuid;
            }

            return SerialNoFormat.EncodeMachineInfo(machine);
        }
    }
}
