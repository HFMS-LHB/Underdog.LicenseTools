using System.Text.Json.Serialization;

namespace Underdog.LicenseGenerator.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClaimValueType
{
    String,
    Integer,
    Boolean,
    Enum,
    Slug
}

/// <summary>
/// 产品方案中按 Scope 定义的扩展 Claim 字段规范。
/// </summary>
public sealed class ClaimFieldSchema
{
    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public ClaimValueType ValueType { get; set; } = ClaimValueType.String;

    public bool IsRequired { get; set; }

    public string DefaultValue { get; set; } = string.Empty;

    public List<string> EnumOptions { get; set; } = new();

    public string? RegexPattern { get; set; }

    public long? MinValue { get; set; }

    public long? MaxValue { get; set; }

    public int? MaxLength { get; set; }

    /// <summary>禁止或保留的取值（如 universal、default），签发时用于拦截误填。</summary>
    public List<string> ReservedValues { get; set; } = new();
}
