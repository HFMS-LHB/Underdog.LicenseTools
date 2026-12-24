using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Services;

public sealed record EntityValidationResult(bool IsValid, string? Error = null);

public sealed record ProductProfileImportResult(
    bool Success,
    ProductProfile? Profile,
    string? MatchedKeyName,
    string? Error = null);

/// <summary>
/// 产品方案与客户档案的业务校验与便携 JSON 导入导出（导出不含私钥，仅含公钥指纹以便跨机自动关联）。
/// </summary>
public static class DirectoryValidators
{
    private static readonly JsonSerializerOptions ExportJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private sealed class PortableProductProfileDto
    {
        public int FormatVersion { get; set; } = 1;
        public string Name { get; set; } = string.Empty;
        public string ProductCode { get; set; } = string.Empty;
        public string? DefaultKeyFingerprint { get; set; }
        public Dictionary<string, ScopePreset> ScopePresets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<ImportMappingPreset> ImportMappings { get; set; } = new();
        public string Notes { get; set; } = string.Empty;
    }

    public static EntityValidationResult ValidateProductProfile(
        ProductProfile profile,
        IEnumerable<ProductProfile> existingProfiles,
        Guid? editingId = null,
        bool requireAtLeastOneScope = false)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var name = (profile.Name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
        {
            return new EntityValidationResult(false, "请填写产品方案名称");
        }

        var code = (profile.ProductCode ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(code))
        {
            return new EntityValidationResult(false, "请填写产品标识");
        }

        if (existingProfiles.Any(p =>
            !p.IsDeleted
            && p.Id != editingId
            && string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            return new EntityValidationResult(false, $"已存在同名产品方案「{name}」");
        }

        if (requireAtLeastOneScope && (profile.ScopePresets == null || profile.ScopePresets.Count == 0))
        {
            return new EntityValidationResult(false, "请至少启用一个适用场景");
        }

        if (profile.ScopePresets != null)
        {
            foreach (var (scopeKey, preset) in profile.ScopePresets)
            {
                if (preset == null)
                {
                    continue;
                }

                // 保证策略与默认授权类型一致
                preset.DefaultLicenseType = preset.GetEffectiveDefaultLicenseType();

                if (preset.DefaultWarnDays < 0 || preset.DefaultWarnDays > 3650)
                {
                    return new EntityValidationResult(false, $"场景「{scopeKey}」的预警天数需在 0–3650 之间");
                }

                var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var field in preset.Claims ?? Enumerable.Empty<ClaimFieldSchema>())
                {
                    var key = (field.Key ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(key))
                    {
                        return new EntityValidationResult(false, $"场景「{scopeKey}」存在未填写参数名的字段");
                    }

                    if (!seenKeys.Add(key))
                    {
                        return new EntityValidationResult(false, $"场景「{scopeKey}」中参数「{key}」重复定义");
                    }

                    if (!string.IsNullOrWhiteSpace(field.RegexPattern))
                    {
                        try
                        {
                            _ = new Regex(field.RegexPattern, RegexOptions.CultureInvariant);
                        }
                        catch (ArgumentException ex)
                        {
                            return new EntityValidationResult(false, $"参数「{key}」的校验规则无效：{ex.Message}");
                        }
                    }

                    if (field.MinValue.HasValue && field.MaxValue.HasValue && field.MinValue.Value > field.MaxValue.Value)
                    {
                        return new EntityValidationResult(false, $"参数「{key}」的最小值不能大于最大值");
                    }
                }
            }
        }

        return new EntityValidationResult(true);
    }

    public static EntityValidationResult ValidateCustomer(
        CustomerRecord customer,
        IEnumerable<CustomerRecord> existingCustomers,
        Guid? editingId = null)
    {
        ArgumentNullException.ThrowIfNull(customer);

        var name = (customer.Name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
        {
            return new EntityValidationResult(false, "请填写客户名称。");
        }

        if (existingCustomers.Any(c =>
            !c.IsDeleted
            && c.Id != editingId
            && string.Equals(c.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            return new EntityValidationResult(false, $"已存在同名客户「{name}」，请勿重复建档。");
        }

        return new EntityValidationResult(true);
    }

    public static string ExportProductProfileJson(ProductProfile profile, IReadOnlyList<KeyRecord> savedKeys)
    {
        ArgumentNullException.ThrowIfNull(profile);

        string? fingerprint = null;
        if (profile.DefaultKeyId.HasValue)
        {
            var matchedKey = savedKeys.FirstOrDefault(k => k.Id == profile.DefaultKeyId.Value);
            fingerprint = matchedKey?.PublicKeyFingerprint;
        }

        var dto = new PortableProductProfileDto
        {
            FormatVersion = 1,
            Name = profile.Name.Trim(),
            ProductCode = profile.ProductCode.Trim(),
            DefaultKeyFingerprint = string.IsNullOrWhiteSpace(fingerprint) ? null : fingerprint,
            ScopePresets = profile.ScopePresets ?? new Dictionary<string, ScopePreset>(StringComparer.OrdinalIgnoreCase),
            ImportMappings = profile.ImportMappings ?? new List<ImportMappingPreset>(),
            Notes = profile.Notes ?? string.Empty
        };

        return JsonSerializer.Serialize(dto, ExportJsonOptions);
    }

    public static ProductProfileImportResult ImportProductProfileJson(
        string json,
        IReadOnlyList<ProductProfile> existingProfiles,
        IReadOnlyList<KeyRecord> savedKeys)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ProductProfileImportResult(false, null, null, "导入的 JSON 内容为空。");
        }

        PortableProductProfileDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<PortableProductProfileDto>(json, ExportJsonOptions);
        }
        catch (Exception ex)
        {
            return new ProductProfileImportResult(false, null, null, "JSON 格式解析失败：" + ex.Message);
        }

        if (dto == null || string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrWhiteSpace(dto.ProductCode))
        {
            return new ProductProfileImportResult(false, null, null, "方案 JSON 缺少必填字段（name 或 productCode）。");
        }

        // 若本机已存在同名方案，自动追加“（导入）”后缀避免直接冲突。
        var uniqueName = MakeUniqueProfileName(dto.Name.Trim(), existingProfiles);

        Guid? matchedKeyId = null;
        string? matchedKeyName = null;
        if (!string.IsNullOrWhiteSpace(dto.DefaultKeyFingerprint))
        {
            var matchedKey = savedKeys.FirstOrDefault(k =>
                !k.IsDeleted
                && string.Equals(k.PublicKeyFingerprint, dto.DefaultKeyFingerprint.Trim(), StringComparison.OrdinalIgnoreCase));
            if (matchedKey != null)
            {
                matchedKeyId = matchedKey.Id;
                matchedKeyName = matchedKey.Name;
            }
        }

        var now = DateTimeOffset.UtcNow;
        var profile = new ProductProfile
        {
            Id = Guid.NewGuid(),
            Name = uniqueName,
            ProductCode = dto.ProductCode.Trim(),
            DefaultKeyId = matchedKeyId,
            ScopePresets = new Dictionary<string, ScopePreset>(dto.ScopePresets ?? new(), StringComparer.OrdinalIgnoreCase),
            ImportMappings = dto.ImportMappings ?? new List<ImportMappingPreset>(),
            Notes = dto.Notes ?? string.Empty,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            IsDeleted = false
        };

        var check = ValidateProductProfile(profile, existingProfiles);
        if (!check.IsValid)
        {
            return new ProductProfileImportResult(false, null, null, check.Error);
        }

        return new ProductProfileImportResult(true, profile, matchedKeyName);
    }

    private static string MakeUniqueProfileName(string baseName, IReadOnlyList<ProductProfile> existing)
    {
        if (!existing.Any(p => !p.IsDeleted && string.Equals(p.Name.Trim(), baseName, StringComparison.OrdinalIgnoreCase)))
        {
            return baseName;
        }

        var candidate = baseName + "（导入）";
        var index = 2;
        while (existing.Any(p => !p.IsDeleted && string.Equals(p.Name.Trim(), candidate, StringComparison.OrdinalIgnoreCase)))
        {
            candidate = $"{baseName}（导入 {index}）";
            index++;
        }

        return candidate;
    }
}
