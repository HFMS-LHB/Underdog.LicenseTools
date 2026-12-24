using System.Globalization;
using System.Text.RegularExpressions;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Services;

public sealed record ClaimValidationError(string Key, string Message, int? LineNumber = null);

public sealed record ClaimsBuildResult(
    bool IsValid,
    Dictionary<string, string> Claims,
    IReadOnlyList<ClaimValidationError> Errors);

/// <summary>
/// 扩展参数四层优先级合并与严格规则校验引擎。
/// 表单场景优先级（低 → 高）：方案默认值 &lt; 客户默认值（按方案场景过滤） &lt; 覆写层 3 &lt; 覆写层 4。
/// 在批量表格导入时，公共表单值作为兜底基础层，表格单行非空列覆写其上。
/// </summary>
public static class ClaimsSchemaEngine
{
    private static readonly Regex DefaultSlugRegex = new("^[a-z0-9][a-z0-9-_.]*$", RegexOptions.Compiled);

    public static Dictionary<string, string> MergeFourLayers(
        ScopePreset? scopePreset,
        IDictionary<string, string>? customerDefaults,
        IDictionary<string, string>? rowOverrides = null,
        IDictionary<string, string>? manualEntries = null)
    {
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var schemaKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Layer 1: 产品方案 Scope 默认值
        if (scopePreset?.Claims != null)
        {
            foreach (var field in scopePreset.Claims)
            {
                if (string.IsNullOrWhiteSpace(field.Key))
                {
                    continue;
                }

                var canonicalKey = field.Key.Trim();
                schemaKeys.Add(canonicalKey);
                if (!string.IsNullOrWhiteSpace(field.DefaultValue))
                {
                    merged[canonicalKey] = field.DefaultValue.Trim();
                }
            }
        }

        // Layer 2: 客户档案默认参数
        // 选定了产品方案场景（scopePreset != null）时，严格仅回填该场景已声明的字段（即使场景字段为空也不回填无关参数），杜绝跨产品/跨场景污染。
        if (customerDefaults != null)
        {
            foreach (var kv in customerDefaults)
            {
                if (string.IsNullOrWhiteSpace(kv.Key))
                {
                    continue;
                }

                var key = kv.Key.Trim();
                if (scopePreset != null && !schemaKeys.Contains(key))
                {
                    continue;
                }

                var canonicalKey = ResolveCanonicalKey(scopePreset, key);
                if (!string.IsNullOrWhiteSpace(kv.Value))
                {
                    merged[canonicalKey] = kv.Value.Trim();
                }
            }
        }

        // Layer 3: 批量表格单行覆写
        ApplyOverlay(merged, scopePreset, rowOverrides);

        // Layer 4: 本次签发表单手填 / 自由增行
        ApplyOverlay(merged, scopePreset, manualEntries);

        return merged;
    }

    public static ClaimsBuildResult ValidateAndBuild(
        ScopePreset? scopePreset,
        IEnumerable<KeyValuePair<string, string>> entries,
        ISet<string>? skipRequiredKeys = null)
    {
        var errors = new List<ClaimValidationError>();
        var rawMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var schemaMap = new Dictionary<string, ClaimFieldSchema>(StringComparer.OrdinalIgnoreCase);

        if (scopePreset?.Claims != null)
        {
            foreach (var field in scopePreset.Claims)
            {
                if (!string.IsNullOrWhiteSpace(field.Key))
                {
                    schemaMap[field.Key.Trim()] = field;
                }
            }
        }

        foreach (var entry in entries)
        {
            var key = (entry.Key ?? string.Empty).Trim();
            var value = (entry.Value ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(key))
            {
                if (!string.IsNullOrEmpty(value))
                {
                    errors.Add(new ClaimValidationError(string.Empty, $"存在未填写参数名的值「{value}」。"));
                }
                continue;
            }

            if (rawMap.ContainsKey(key))
            {
                errors.Add(new ClaimValidationError(key, $"扩展参数「{key}」存在重复定义（不区分大小写）。"));
                continue;
            }

            rawMap[key] = value;
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        // 先按 Schema 严格校验所有声明字段
        foreach (var field in schemaMap.Values)
        {
            var canonicalKey = field.Key.Trim();
            var label = string.IsNullOrWhiteSpace(field.Label) ? canonicalKey : $"{field.Label} ({canonicalKey})";
            rawMap.TryGetValue(canonicalKey, out var value);
            value = (value ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(value))
            {
                var skippedByTableColumn = skipRequiredKeys != null && skipRequiredKeys.Contains(canonicalKey);
                if (field.IsRequired && !skippedByTableColumn)
                {
                    errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」为必填扩展字段，不能为空。"));
                }

                continue; // 非必填或由表格列逐行提供，公共表单层不阻断
            }

            var normalizedValue = ValidateSchemaValue(field, label, value, errors);
            if (normalizedValue != null)
            {
                result[canonicalKey] = normalizedValue;
            }
        }

        // 再处理 Schema 之外的自由扩展键值对
        foreach (var kv in rawMap)
        {
            if (schemaMap.ContainsKey(kv.Key))
            {
                continue;
            }

            if (string.IsNullOrEmpty(kv.Value))
            {
                continue; // 可选留空不写入
            }

            result[kv.Key] = kv.Value;
        }

        return new ClaimsBuildResult(errors.Count == 0, result, errors);
    }

    /// <summary>
    /// 严格解析纯文本 <c>key=value</c> 扩展参数：缺等号、空键、重复键全部返回带真实行号的错误，绝不静默吞掉。
    /// 键有效但值为空的行（如 <c>model=</c>）默认标记为警告或省略（按 <paramref name="rejectEmptyValues"/> 控制）。
    /// </summary>
    public static ClaimsBuildResult ParseRawClaimsStrict(
        string? rawText,
        ScopePreset? scopePreset = null,
        bool rejectEmptyValues = false,
        ISet<string>? skipRequiredKeys = null)
    {
        var errors = new List<ClaimValidationError>();
        var pairs = new List<KeyValuePair<string, string>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(rawText))
        {
            var normalized = rawText.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace("\r", "\n", StringComparison.Ordinal);
            var lines = normalized.Split('\n');

            for (var i = 0; i < lines.Length; i++)
            {
                var lineNo = i + 1;
                var line = lines[i].Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                {
                    continue;
                }

                var eqIdx = line.IndexOf('=');
                if (eqIdx < 0)
                {
                    errors.Add(new ClaimValidationError(string.Empty, $"第 {lineNo} 行缺少 '='（应为 key=value 格式）：{line}", lineNo));
                    continue;
                }

                var key = line[..eqIdx].Trim();
                var value = line[(eqIdx + 1)..].Trim();

                if (string.IsNullOrEmpty(key))
                {
                    errors.Add(new ClaimValidationError(string.Empty, $"第 {lineNo} 行键名不能为空。", lineNo));
                    continue;
                }

                if (!seen.Add(key))
                {
                    errors.Add(new ClaimValidationError(key, $"第 {lineNo} 行键名「{key}」重复定义。", lineNo));
                    continue;
                }

                if (string.IsNullOrEmpty(value) && rejectEmptyValues)
                {
                    errors.Add(new ClaimValidationError(key, $"第 {lineNo} 行「{key}」的值不能为空（若无需写入请删除该行）。", lineNo));
                    continue;
                }

                pairs.Add(new KeyValuePair<string, string>(key, value));
            }
        }

        if (errors.Count > 0)
        {
            return new ClaimsBuildResult(false, new Dictionary<string, string>(StringComparer.Ordinal), errors);
        }

        return ValidateAndBuild(scopePreset, pairs, skipRequiredKeys);
    }

    private static string? ValidateSchemaValue(
        ClaimFieldSchema field,
        string label,
        string value,
        List<ClaimValidationError> errors)
    {
        var canonicalKey = field.Key.Trim();
        var resultValue = value;

        if (field.ValueType == ClaimValueType.Slug)
        {
            resultValue = value.Trim().ToLowerInvariant();
        }

        if (field.MaxLength.HasValue && resultValue.Length > field.MaxLength.Value)
        {
            errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」长度不能超过 {field.MaxLength.Value} 个字符。"));
            return null;
        }

        if (field.ReservedValues != null && field.ReservedValues.Any(r => string.Equals(r, resultValue, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」不能使用系统保留值「{resultValue}」。"));
            return null;
        }

        switch (field.ValueType)
        {
            case ClaimValueType.Integer:
                if (!long.TryParse(resultValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
                {
                    errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」必须为整数，当前值「{resultValue}」无效。"));
                    return null;
                }

                if (field.MinValue.HasValue && intVal < field.MinValue.Value)
                {
                    errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」不能小于 {field.MinValue.Value}。"));
                    return null;
                }

                if (field.MaxValue.HasValue && intVal > field.MaxValue.Value)
                {
                    errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」不能大于 {field.MaxValue.Value}。"));
                    return null;
                }

                resultValue = intVal.ToString(CultureInfo.InvariantCulture);
                break;

            case ClaimValueType.Boolean:
                if (!bool.TryParse(resultValue, out var boolVal))
                {
                    errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」必须为 true 或 false。"));
                    return null;
                }

                resultValue = boolVal ? "true" : "false";
                break;

            case ClaimValueType.Enum:
                if (field.EnumOptions != null && field.EnumOptions.Count > 0)
                {
                    var match = field.EnumOptions.FirstOrDefault(o => string.Equals(o, resultValue, StringComparison.OrdinalIgnoreCase));
                    if (match == null)
                    {
                        errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」取值「{resultValue}」不在允许选项中（可选：{string.Join(" / ", field.EnumOptions)}）。"));
                        return null;
                    }

                    resultValue = match;
                }
                break;

            case ClaimValueType.Slug:
                var slugPattern = string.IsNullOrWhiteSpace(field.RegexPattern)
                    ? DefaultSlugRegex
                    : new Regex(field.RegexPattern, RegexOptions.CultureInvariant);
                if (!slugPattern.IsMatch(resultValue))
                {
                    errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」格式无效（仅支持小写字母、数字及 -_. 字符）：{resultValue}"));
                    return null;
                }
                break;

            case ClaimValueType.String:
            default:
                if (!string.IsNullOrWhiteSpace(field.RegexPattern)
                    && !Regex.IsMatch(resultValue, field.RegexPattern, RegexOptions.CultureInvariant))
                {
                    errors.Add(new ClaimValidationError(canonicalKey, $"「{label}」不符合格式要求：{resultValue}"));
                    return null;
                }
                break;
        }

        return resultValue;
    }

    private static void ApplyOverlay(
        Dictionary<string, string> target,
        ScopePreset? scopePreset,
        IDictionary<string, string>? overlay)
    {
        if (overlay == null)
        {
            return;
        }

        foreach (var kv in overlay)
        {
            if (string.IsNullOrWhiteSpace(kv.Key))
            {
                continue;
            }

            var canonicalKey = ResolveCanonicalKey(scopePreset, kv.Key.Trim());
            var val = (kv.Value ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(val))
            {
                target.Remove(canonicalKey);
            }
            else
            {
                target[canonicalKey] = val;
            }
        }
    }

    private static string ResolveCanonicalKey(ScopePreset? scopePreset, string key)
    {
        var match = scopePreset?.Claims?.FirstOrDefault(c => string.Equals(c.Key?.Trim(), key, StringComparison.OrdinalIgnoreCase));
        return !string.IsNullOrWhiteSpace(match?.Key) ? match.Key.Trim() : key;
    }
}
