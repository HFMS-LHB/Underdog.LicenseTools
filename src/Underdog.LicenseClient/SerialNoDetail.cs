using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 机器码的解码结果。v2 机器码会列出参与生成的硬件项及其值；
    /// v1 旧机器码没有记录硬件组成，只能给出解密后的原始硬件信息串。
    /// </summary>
    public sealed class SerialNoDetail
    {
        internal SerialNoDetail(
            string serialNo,
            int formatVersion,
            IReadOnlyList<HardwareComponentValue> components,
            int requiredMatchCount,
            string? legacyPayload)
        {
            SerialNo = serialNo;
            FormatVersion = formatVersion;
            Components = components;
            RequiredMatchCount = requiredMatchCount;
            LegacyPayload = legacyPayload;
        }

        /// <summary>机器码原文。</summary>
        public string SerialNo { get; }

        /// <summary>格式版本：1 = 旧格式，2 = 自描述格式。</summary>
        public int FormatVersion { get; }

        /// <summary>是否记录了参与生成的硬件项。</summary>
        public bool IsSelfDescribing => FormatVersion >= 2;

        /// <summary>0 表示要求全部一致。</summary>
        public int RequiredMatchCount { get; }

        /// <summary>参与生成的硬件项（v1 为空）。</summary>
        public IReadOnlyList<HardwareComponentValue> Components { get; }

        /// <summary>v1 机器码解密后的硬件信息串。</summary>
        public string? LegacyPayload { get; }

        /// <summary>匹配要求说明。</summary>
        public string MatchRequirementText
            => RequiredMatchCount <= 0 ? "全部一致" : $"至少 {RequiredMatchCount} 项一致";

        /// <summary>格式化为可直接显示的多行文本。</summary>
        public string ToDisplayString()
        {
            var builder = new StringBuilder();
            builder.AppendLine($"格式版本: v{FormatVersion}（{(IsSelfDescribing ? "自描述，记录参与硬件" : "旧格式，未记录参与硬件")}）");

            if (!IsSelfDescribing)
            {
                builder.AppendLine("硬件信息串: " + LegacyPayload);
                return builder.ToString().TrimEnd();
            }

            builder.AppendLine($"参与硬件: {Components.Count} 项，匹配要求: {MatchRequirementText}");
            foreach (var item in Components)
            {
                builder.AppendLine($"  [{item.Code,-4}] {item.DisplayName,-16} = {item.Value}");
            }

            return builder.ToString().TrimEnd();
        }

        /// <summary>参与硬件项的单行摘要，例如 <c>UUID, SYS, BB</c>。</summary>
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

        /// <summary>机器码中记录的值。</summary>
        public HardwareComponentValue Expected { get; }

        /// <summary>当前机器采集到的值。</summary>
        public HardwareComponentValue Actual { get; }

        /// <summary>对应的硬件项。</summary>
        public HardwareComponent Component => Expected.Component;

        /// <summary>机器码中的硬件编码。</summary>
        public string Code => Expected.Code;

        /// <summary>硬件项显示名称。</summary>
        public string DisplayName => Expected.DisplayName;

        /// <summary>机器码中记录的值。</summary>
        public string? ExpectedValue => Expected.Value;

        /// <summary>当前机器采集到的值。</summary>
        public string? ActualValue => Actual.Value;

        /// <summary>当前机器是否采集到该项。</summary>
        public bool ActualAvailable => Actual.IsAvailable;

        /// <summary>采集失败原因。</summary>
        public string? ActualError => Actual.Error;

        /// <summary>是否匹配。</summary>
        public bool Matched { get; }
    }

    /// <summary>
    /// 授权校验的详细结果，用于定位“机器码不一致/授权无效”的具体原因。
    /// </summary>
    public sealed class LicenseVerificationResult
    {
        internal LicenseVerificationResult(
            bool isValid,
            string? error,
            bool signatureValid,
            bool hardwareValid,
            bool timeValid,
            int formatVersion,
            string? serialNo,
            IReadOnlyList<HardwareMatchResult> hardwareMatches,
            int requiredMatchCount,
            DateTimeOffset? startTime,
            DateTimeOffset? endTime,
            DateTimeOffset? lastVerifyTime)
        {
            IsValid = isValid;
            Error = error;
            SignatureValid = signatureValid;
            HardwareValid = hardwareValid;
            TimeValid = timeValid;
            FormatVersion = formatVersion;
            SerialNo = serialNo;
            HardwareMatches = hardwareMatches;
            RequiredMatchCount = requiredMatchCount;
            StartTime = startTime;
            EndTime = endTime;
            LastVerifyTime = lastVerifyTime;
        }

        /// <summary>授权是否有效。</summary>
        public bool IsValid { get; }

        /// <summary>无效原因；有效时为 null。</summary>
        public string? Error { get; }

        /// <summary>RSA 签名是否通过。</summary>
        public bool SignatureValid { get; }

        /// <summary>硬件是否匹配。</summary>
        public bool HardwareValid { get; }

        /// <summary>授权时间是否有效。</summary>
        public bool TimeValid { get; }

        /// <summary>机器码格式版本。</summary>
        public int FormatVersion { get; }

        /// <summary>机器码原文。</summary>
        public string? SerialNo { get; }

        /// <summary>逐项硬件比对结果。</summary>
        public IReadOnlyList<HardwareMatchResult> HardwareMatches { get; }

        /// <summary>0 表示要求全部一致。</summary>
        public int RequiredMatchCount { get; }

        /// <summary>匹配成功数。</summary>
        public int MatchedCount => HardwareMatches.Count(m => m.Matched);

        /// <summary>授权起始时间。</summary>
        public DateTimeOffset? StartTime { get; }

        /// <summary>授权终止时间。</summary>
        public DateTimeOffset? EndTime { get; }

        /// <summary>上次验证时间。</summary>
        public DateTimeOffset? LastVerifyTime { get; }

        /// <summary>格式化为可直接显示的多行文本。</summary>
        public string ToDisplayString()
        {
            var builder = new StringBuilder();
            builder.AppendLine(IsValid ? "授权结果: 有效" : "授权结果: 无效");
            if (!string.IsNullOrEmpty(Error))
            {
                builder.AppendLine("原因: " + Error);
            }

            builder.AppendLine($"签名: {(SignatureValid ? "通过" : "未通过")}");
            if (FormatVersion > 0)
            {
                builder.AppendLine($"机器码格式: v{FormatVersion}");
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

            if (StartTime.HasValue && EndTime.HasValue)
            {
                builder.AppendLine($"授权时间: {FormatTime(StartTime.Value)} ~ {FormatTime(EndTime.Value)}");
            }

            if (LastVerifyTime.HasValue)
            {
                builder.AppendLine($"上次验证: {FormatTime(LastVerifyTime.Value)}");
            }

            return builder.ToString().TrimEnd();
        }

        private static string FormatTime(DateTimeOffset value)
            => value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz");

        internal static LicenseVerificationResult Invalid(string error)
            => new(
                isValid: false,
                error,
                signatureValid: false,
                hardwareValid: false,
                timeValid: false,
                formatVersion: 0,
                serialNo: null,
                hardwareMatches: Array.Empty<HardwareMatchResult>(),
                requiredMatchCount: 0,
                startTime: null,
                endTime: null,
                lastVerifyTime: null);
    }
}
