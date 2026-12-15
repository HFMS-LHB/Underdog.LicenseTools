using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 标准授权范围常量。单机软件默认使用 <see cref="Standalone"/>；C/S 架构可按需使用 <see cref="Server"/> 与 <see cref="Device"/>。
    /// </summary>
    public static class LicenseScopes
    {
        public const string Standalone = "standalone";
        public const string Server = "server";
        public const string Device = "device";
    }

    /// <summary>
    /// 标准授权类型常量。
    /// </summary>
    public static class LicenseTypes
    {
        public const string Trial = "trial";
        public const string Official = "official";
    }

    /// <summary>
    /// 授权校验状态枚举。
    /// </summary>
    public enum LicenseStatus
    {
        /// <summary>授权有效且不在预警期内。</summary>
        Valid = 0,

        /// <summary>授权有效，但已进入提前预警期。</summary>
        ExpiringSoon = 1,

        /// <summary>授权尚未到达生效时间。</summary>
        NotStarted = 2,

        /// <summary>授权已过期。</summary>
        Expired = 3,

        /// <summary>检测到系统时钟明显回拨。</summary>
        ClockRollback = 4,

        /// <summary>硬件指纹不匹配。</summary>
        HardwareMismatch = 5,

        /// <summary>RSA 签名校验失败。</summary>
        InvalidSignature = 6,

        /// <summary>授权范围（scope）与当前期望不匹配。</summary>
        ScopeMismatch = 7,

        /// <summary>产品标识（product）与当前期望不匹配。</summary>
        ProductMismatch = 8,

        /// <summary>授权文本或载荷格式无效。</summary>
        InvalidFormat = 9,

        /// <summary>本地防回拨状态文件损坏或被篡改。</summary>
        StateCorrupted = 10,
    }

    /// <summary>
    /// 机器硬件指纹信息（用于 UGM3 机器码及 UGL3 授权载荷）。
    /// </summary>
    public sealed class LicenseMachineInfo
    {
        /// <summary>0 表示要求全部一致；大于 0 表示至少匹配指定数量。</summary>
        [JsonPropertyName("requiredMatchCount")]
        public int RequiredMatchCount { get; set; }

        /// <summary>硬件编码（如 UUID / MG / CPU / DISK / MAC）到规范化硬件值的映射。</summary>
        [JsonPropertyName("components")]
        public Dictionary<string, string> Components { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>实际生效的最少匹配项数。</summary>
        [JsonIgnore]
        public int EffectiveRequiredMatchCount
            => RequiredMatchCount <= 0 || RequiredMatchCount >= Components.Count
                ? Components.Count
                : RequiredMatchCount;

        /// <summary>转换为固定顺序的硬件项列表。</summary>
        public IReadOnlyList<HardwareComponentValue> ToComponentValues()
        {
            var result = new List<HardwareComponentValue>(Components.Count);
            foreach (var descriptor in HardwareComponentCatalog.All)
            {
                if (Components.TryGetValue(descriptor.Code, out var value) && !string.IsNullOrWhiteSpace(value))
                {
                    result.Add(HardwareComponentValue.Available(descriptor.Component, value));
                }
            }

            return result;
        }
    }

    /// <summary>
    /// UGL3 授权载荷（整体由厂商 RSA 私钥签名防篡改）。
    /// </summary>
    public sealed class LicensePayload
    {
        /// <summary>格式版本号，固定为 3。</summary>
        [JsonPropertyName("ver")]
        public int Ver { get; set; } = 3;

        /// <summary>授权唯一标识（GUID）。</summary>
        [JsonPropertyName("licenseId")]
        public string LicenseId { get; set; } = string.Empty;

        /// <summary>产品唯一标识（如 ykPassportSys），可按产品隔离防串用。</summary>
        [JsonPropertyName("product")]
        public string Product { get; set; } = string.Empty;

        /// <summary>授权范围：默认 standalone，C/S 项目可用 server / device。</summary>
        [JsonPropertyName("scope")]
        public string Scope { get; set; } = LicenseScopes.Standalone;

        /// <summary>授权类型：trial（试用）或 official（正式）。</summary>
        [JsonPropertyName("type")]
        public string Type { get; set; } = LicenseTypes.Official;

        /// <summary>是否永久有效（true 时忽略 EndTime）。</summary>
        [JsonPropertyName("isPermanent")]
        public bool IsPermanent { get; set; }

        /// <summary>签发时间（UTC Unix 秒），用于防旧授权覆盖新授权的降级攻击。</summary>
        [JsonPropertyName("issuedAt")]
        public long IssuedAt { get; set; }

        /// <summary>生效时间（UTC Unix 秒）。</summary>
        [JsonPropertyName("startTime")]
        public long StartTime { get; set; }

        /// <summary>到期时间（UTC Unix 秒）；永久授权时为 null。</summary>
        [JsonPropertyName("endTime")]
        public long? EndTime { get; set; }

        /// <summary>提前预警天数（0 表示不预警，默认 15 天）。</summary>
        [JsonPropertyName("warnDays")]
        public int WarnDays { get; set; } = 15;

        /// <summary>客户名称或标识（可选）。</summary>
        [JsonPropertyName("customer")]
        public string? Customer { get; set; }

        /// <summary>绑定的硬件指纹信息。</summary>
        [JsonPropertyName("machine")]
        public LicenseMachineInfo Machine { get; set; } = new();

        /// <summary>通用扩展键值字典（例如 maxDevices、deviceModel、features 等）。</summary>
        [JsonPropertyName("claims")]
        public Dictionary<string, string> Claims { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonIgnore]
        public DateTimeOffset IssuedAtUtc => DateTimeOffset.FromUnixTimeSeconds(IssuedAt);

        [JsonIgnore]
        public DateTimeOffset StartTimeUtc => DateTimeOffset.FromUnixTimeSeconds(StartTime);

        [JsonIgnore]
        public DateTimeOffset? EndTimeUtc => EndTime.HasValue ? DateTimeOffset.FromUnixTimeSeconds(EndTime.Value) : null;

        /// <summary>读取指定扩展声明值。</summary>
        public string? GetClaim(string key)
        {
            if (string.IsNullOrWhiteSpace(key) || Claims == null)
            {
                return null;
            }

            foreach (var kv in Claims)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return kv.Value;
                }
            }

            return null;
        }

        /// <summary>读取整数类型的扩展声明值。</summary>
        public int? GetIntClaim(string key)
        {
            var raw = GetClaim(key);
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
        }

        /// <summary>计算距离到期的剩余天数（永久授权返回 null；已过期返回 0）。</summary>
        public int? GetRemainingDays(DateTimeOffset referenceUtcNow)
        {
            if (IsPermanent || !EndTime.HasValue)
            {
                return null;
            }

            var remaining = EndTimeUtc!.Value - referenceUtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                return 0;
            }

            return (int)Math.Ceiling(remaining.TotalDays);
        }
    }

    /// <summary>
    /// 授权校验选项。
    /// </summary>
    public sealed class LicenseValidationOptions
    {
        /// <summary>默认允许的系统时钟小幅校时回拨容忍秒数（10 分钟）。</summary>
        public const int DefaultClockRollbackToleranceSeconds = 600;

        /// <summary>期望的产品标识；非空时要求与载荷中的 product 严格一致（忽略大小写）。</summary>
        public string? ExpectedProduct { get; set; }

        /// <summary>期望的授权范围；非空时要求与载荷中的 scope 严格一致（忽略大小写）。</summary>
        public string? ExpectedScope { get; set; }

        /// <summary>
        /// 参考当前 UTC 时间；为空时使用本机 <see cref="DateTimeOffset.UtcNow"/>。
        /// 在 C/S 架构中，上位机可传入服务端权威 UTC 时间进行校验。
        /// </summary>
        public DateTimeOffset? ReferenceUtcNow { get; set; }

        /// <summary>时钟回拨容忍秒数，默认 600 秒（10 分钟）。</summary>
        public int ClockRollbackToleranceSeconds { get; set; } = DefaultClockRollbackToleranceSeconds;

        /// <summary>Linux 宿主机根目录前缀（容器挂载场景）；为空时读取环境变量或默认 /。</summary>
        public string? HostRootPath { get; set; }
    }
}
