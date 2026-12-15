using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 机器码的解码结果。机器码会列出参与生成的硬件项及其值。
    /// </summary>
    public sealed class SerialNoDetail
    {
        internal SerialNoDetail(
            string serialNo,
            IReadOnlyList<HardwareComponentValue> components,
            int requiredMatchCount,
            LicenseMachineInfo machineInfo)
        {
            SerialNo = serialNo;
            Components = components;
            RequiredMatchCount = requiredMatchCount;
            MachineInfo = machineInfo;
        }

        /// <summary>机器码原文（UGM3. 开头）。</summary>
        public string SerialNo { get; }

        /// <summary>0 表示要求全部一致。</summary>
        public int RequiredMatchCount { get; }

        /// <summary>参与生成的硬件项。</summary>
        public IReadOnlyList<HardwareComponentValue> Components { get; }

        /// <summary>底层结构化硬件指纹对象。</summary>
        public LicenseMachineInfo MachineInfo { get; }

        /// <summary>匹配要求说明。</summary>
        public string MatchRequirementText
            => RequiredMatchCount <= 0 ? "全部一致" : $"至少 {RequiredMatchCount} 项一致";

        /// <summary>格式化为可直接显示的多行文本。</summary>
        public string ToDisplayString()
        {
            var builder = new StringBuilder();
            builder.AppendLine($"参与硬件: {Components.Count} 项，匹配要求: {MatchRequirementText}");
            foreach (var item in Components)
            {
                builder.AppendLine($"  [{item.Code,-4}] {item.DisplayName,-16} = {item.Value}");
            }

            return builder.ToString().TrimEnd();
        }

        /// <summary>参与硬件项的单行摘要，例如 <c>MG(系统安装标识), CPU(CPU 序列号)</c>。</summary>
        public string ComponentSummary
            => Components.Count == 0
                ? string.Empty
                : string.Join(", ", Components.Select(c => $"{c.Code}({c.DisplayName})"));
    }

    /// <summary>
    /// 单个硬件项的比对结果。
    /// </summary>
    public sealed class HardwareMatchResult
    {
        internal HardwareMatchResult(HardwareComponentValue expected, HardwareComponentValue actual)
        {
            Expected = expected;
            Actual = actual;
            Matched = expected.IsAvailable
                && actual.IsAvailable
                && string.Equals(expected.Value, actual.Value, StringComparison.Ordinal);
        }

        /// <summary>授权中记录的值。</summary>
        public HardwareComponentValue Expected { get; }

        /// <summary>当前目标采集到的值。</summary>
        public HardwareComponentValue Actual { get; }

        public HardwareComponent Component => Expected.Component;

        public string Code => Expected.Code;

        public string DisplayName => Expected.DisplayName;

        public string? ExpectedValue => Expected.Value;

        public string? ActualValue => Actual.Value;

        public bool ActualAvailable => Actual.IsAvailable;

        public string? ActualError => Actual.Error;

        public bool Matched { get; }
    }

    /// <summary>
    /// 完整的授权校验结果（包含签名、产品/范围、硬件逐项比对、有效期、预警与防回拨状态）。
    /// </summary>
    public sealed class LicenseVerificationResult
    {
        internal LicenseVerificationResult(
            LicenseStatus status,
            string? error,
            bool signatureValid,
            bool productValid,
            bool scopeValid,
            bool hardwareValid,
            bool timeValid,
            bool clockRollbackDetected,
            int? remainingDays,
            LicensePayload? payload,
            string? serialNo,
            IReadOnlyList<HardwareMatchResult> hardwareMatches,
            DateTimeOffset? lastVerifyTime)
        {
            Status = status;
            Error = error;
            SignatureValid = signatureValid;
            ProductValid = productValid;
            ScopeValid = scopeValid;
            HardwareValid = hardwareValid;
            TimeValid = timeValid;
            ClockRollbackDetected = clockRollbackDetected;
            RemainingDays = remainingDays;
            Payload = payload;
            SerialNo = serialNo;
            HardwareMatches = hardwareMatches;
            LastVerifyTime = lastVerifyTime;
        }

        /// <summary>授权状态。</summary>
        public LicenseStatus Status { get; }

        /// <summary>授权是否有效（Valid 或 ExpiringSoon 均视为有效）。</summary>
        public bool IsValid => Status is LicenseStatus.Valid or LicenseStatus.ExpiringSoon;

        /// <summary>是否处于提前预警期内。</summary>
        public bool IsExpiringSoon => Status == LicenseStatus.ExpiringSoon;

        /// <summary>是否检测到明显时钟回拨。</summary>
        public bool ClockRollbackDetected { get; }

        /// <summary>剩余天数（永久授权为 null；已过期为 0）。</summary>
        public int? RemainingDays { get; }

        /// <summary>无效原因；有效时为 null。</summary>
        public string? Error { get; }

        public bool SignatureValid { get; }

        public bool ProductValid { get; }

        public bool ScopeValid { get; }

        public bool HardwareValid { get; }

        public bool TimeValid { get; }

        /// <summary>解析出的 v3 授权载荷。</summary>
        public LicensePayload? Payload { get; }

        /// <summary>由授权载荷重建的 UGM3 机器码原文。</summary>
        public string? SerialNo { get; }

        /// <summary>逐项硬件比对结果。</summary>
        public IReadOnlyList<HardwareMatchResult> HardwareMatches { get; }

        public int RequiredMatchCount => Payload?.Machine.RequiredMatchCount ?? 0;

        public int MatchedCount => HardwareMatches.Count(m => m.Matched);

        public DateTimeOffset? StartTime => Payload?.StartTimeUtc;

        public DateTimeOffset? EndTime => Payload?.EndTimeUtc;

        public DateTimeOffset? LastVerifyTime { get; }

        /// <summary>格式化为可直接显示的多行文本。</summary>
        public string ToDisplayString()
        {
            var builder = new StringBuilder();
            builder.AppendLine($"授权结果: {FormatStatus(Status)}");
            if (!string.IsNullOrEmpty(Error))
            {
                builder.AppendLine("原因: " + Error);
            }

            builder.AppendLine($"签名: {(SignatureValid ? "通过" : "未通过")}");

            if (Payload != null)
            {
                if (!string.IsNullOrWhiteSpace(Payload.Product))
                {
                    builder.AppendLine($"产品: {Payload.Product}  范围: {Payload.Scope}  类型: {(Payload.Type == LicenseTypes.Trial ? "试用" : "正式")}");
                }
                else
                {
                    builder.AppendLine($"范围: {Payload.Scope}  类型: {(Payload.Type == LicenseTypes.Trial ? "试用" : "正式")}");
                }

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
                    var remainText = RemainingDays.HasValue ? $"（剩余 {RemainingDays.Value} 天）" : string.Empty;
                    builder.AppendLine($"授权时间: {FormatTime(Payload.StartTimeUtc)} ~ {FormatTime(Payload.EndTimeUtc.Value)}{remainText}");
                }

                if (Payload.Claims.Count > 0)
                {
                    builder.AppendLine("扩展字段: " + string.Join(", ", Payload.Claims.Select(kv => $"{kv.Key}={kv.Value}")));
                }
            }

            if (HardwareMatches.Count > 0)
            {
                var requirement = RequiredMatchCount <= 0 ? "全部一致" : $"至少 {RequiredMatchCount} 项";
                builder.AppendLine($"硬件: {MatchedCount}/{HardwareMatches.Count} 项匹配（要求 {requirement}）");
                foreach (var item in HardwareMatches)
                {
                    var mark = item.Matched ? "✓" : "✗";
                    var line = $"  [{mark}] {item.Code,-4} {item.DisplayName}";
                    if (!item.Matched)
                    {
                        line += $"：授权={item.ExpectedValue ?? "(无)"}，当前={item.ActualValue ?? "(未获取)"}";
                        if (!string.IsNullOrEmpty(item.ActualError))
                        {
                            line += $"（{item.ActualError}）";
                        }
                    }

                    builder.AppendLine(line);
                }
            }

            if (LastVerifyTime.HasValue)
            {
                builder.AppendLine($"上次验证高水位: {FormatTime(LastVerifyTime.Value)}");
            }

            return builder.ToString().TrimEnd();
        }

        private static string FormatStatus(LicenseStatus status) => status switch
        {
            LicenseStatus.Valid => "有效",
            LicenseStatus.ExpiringSoon => "有效（即将到期）",
            LicenseStatus.NotStarted => "尚未生效",
            LicenseStatus.Expired => "已过期",
            LicenseStatus.ClockRollback => "系统时间异常回拨",
            LicenseStatus.HardwareMismatch => "硬件不匹配",
            LicenseStatus.InvalidSignature => "签名无效",
            LicenseStatus.ScopeMismatch => "授权范围不匹配",
            LicenseStatus.ProductMismatch => "产品标识不匹配",
            LicenseStatus.StateCorrupted => "状态文件损坏",
            _ => "格式无效",
        };

        private static string FormatTime(DateTimeOffset value)
            => value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz");

        internal static LicenseVerificationResult Invalid(LicenseStatus status, string error)
            => new(
                status,
                error,
                signatureValid: false,
                productValid: false,
                scopeValid: false,
                hardwareValid: false,
                timeValid: false,
                clockRollbackDetected: status == LicenseStatus.ClockRollback,
                remainingDays: null,
                payload: null,
                serialNo: null,
                hardwareMatches: Array.Empty<HardwareMatchResult>(),
                lastVerifyTime: null);
    }
}
