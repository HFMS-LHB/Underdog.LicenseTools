using System.Globalization;
using MiniExcelLibs;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Services;

public enum TabularImportRowStatus
{
    Ready,
    SkippedEmptyMachineCode,
    DuplicateMachineCode,
    InvalidMachineCode,
    InvalidClaims
}

public sealed record TabularSourceRow(int RowNumber, IReadOnlyDictionary<string, string> Cells);

public sealed record TabularFileData(
    string FileName,
    bool IsExcel,
    IReadOnlyList<string> SheetNames,
    string ActiveSheetName,
    IReadOnlyList<string> Headers,
    IReadOnlyList<TabularSourceRow> Rows);

public sealed record TabularImportPreviewRow(
    int SourceRowNumber,
    string TargetLabel,
    string MachineCode,
    string MachineHash,
    Dictionary<string, string> ClaimOverrides,
    TabularImportRowStatus Status,
    string StatusMessage,
    bool IsSelectedByDefault,
    Dictionary<string, string>? EffectiveClaims = null);

public sealed record SuggestedImportMapping(
    ImportMappingPreset Mapping,
    bool MatchedSavedPreset,
    string? MatchedPresetName);

/// <summary>
/// CSV / Excel (.xlsx) 批量设备清单读取、列映射智能匹配与逐行预览校验引擎。
/// </summary>
public static class TabularBatchImportService
{
    private static readonly string[] MachineCodeColumnHints =
        ["ugm3", "机器码", "machinecode", "machine_code", "serialno", "serial_no", "hardwarecode"];

    private static readonly string[] TargetLabelColumnHints =
        ["设备编号", "deviceno", "device_no", "编号", "设备名称", "devicename", "device_name", "label", "hostname", "名称"];

    public static bool IsExcelFile(string? fileName)
        => !string.IsNullOrWhiteSpace(fileName)
           && fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<string> GetSheetNames(byte[] fileBytes, string fileName)
    {
        if (!IsExcelFile(fileName))
        {
            return new[] { "CSV" };
        }

        using var ms = new MemoryStream(fileBytes, writable: false);
        var names = MiniExcel.GetSheetNames(ms);
        return names.Count > 0 ? names : new[] { "Sheet1" };
    }

    public static TabularFileData ReadTable(byte[] fileBytes, string fileName, string? sheetName = null)
    {
        ArgumentNullException.ThrowIfNull(fileBytes);
        var isExcel = IsExcelFile(fileName);
        var sheets = GetSheetNames(fileBytes, fileName);
        var activeSheet = !string.IsNullOrWhiteSpace(sheetName) && sheets.Contains(sheetName)
            ? sheetName
            : sheets[0];

        using var ms = new MemoryStream(fileBytes, writable: false);
        var rawRows = isExcel
            ? MiniExcel.Query(ms, useHeaderRow: false, sheetName: activeSheet, excelType: ExcelType.XLSX).ToList()
            : MiniExcel.Query(ms, useHeaderRow: false, excelType: ExcelType.CSV).ToList();

        if (rawRows.Count == 0)
        {
            return new TabularFileData(fileName, isExcel, sheets, activeSheet, Array.Empty<string>(), Array.Empty<TabularSourceRow>());
        }

        // 第 1 行作为表头（保留列位 Key，兼容重复或空列名）
        Dictionary<string, string> headerDict = ToStringDictionary((object)rawRows[0]);
        var columnOrder = new List<(string RawKey, string HeaderName)>();
        var usedHeaderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var colIndex = 0;

        foreach (var kv in headerDict)
        {
            colIndex++;
            var baseName = string.IsNullOrWhiteSpace(kv.Value) ? $"列{colIndex}" : kv.Value.Trim();
            var uniqueName = baseName;
            var dupIdx = 2;
            while (!usedHeaderNames.Add(uniqueName))
            {
                uniqueName = $"{baseName}_{dupIdx}";
                dupIdx++;
            }

            columnOrder.Add((kv.Key, uniqueName));
        }

        var headers = columnOrder.Select(c => c.HeaderName).ToList();
        var dataRows = new List<TabularSourceRow>();

        for (var i = 1; i < rawRows.Count; i++)
        {
            Dictionary<string, string> rawRowDict = ToStringDictionary((object)rawRows[i]);
            var cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var hasAnyValue = false;

            foreach (var (rawKey, headerName) in columnOrder)
            {
                rawRowDict.TryGetValue(rawKey, out string? cellVal);
                var trimmed = (cellVal ?? string.Empty).Trim();
                if (trimmed.Length > 0)
                {
                    hasAnyValue = true;
                }

                cells[headerName] = trimmed;
            }

            if (hasAnyValue)
            {
                // 行号为 1-based Excel/CSV 行号（表头为第 1 行，首条数据为第 2 行）
                dataRows.Add(new TabularSourceRow(i + 1, cells));
            }
        }

        return new TabularFileData(fileName, isExcel, sheets, activeSheet, headers, dataRows);
    }

    public static SuggestedImportMapping SuggestMapping(
        IReadOnlyList<string> headers,
        ProductProfile? activeProfile,
        string activeScope)
    {
        var headerSet = new HashSet<string>(headers, StringComparer.OrdinalIgnoreCase);

        // 1. 优先匹配当前产品方案已保存的列映射预设
        if (activeProfile?.ImportMappings != null)
        {
            var orderedPresets = activeProfile.ImportMappings
                .OrderBy(m => string.Equals(m.Scope, activeScope, StringComparison.OrdinalIgnoreCase) ? 0 : 1);

            foreach (var preset in orderedPresets)
            {
                if (!string.IsNullOrWhiteSpace(preset.MachineCodeColumn) && headerSet.Contains(preset.MachineCodeColumn))
                {
                    var matchedClaimCols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kv in preset.ClaimColumns ?? new Dictionary<string, string>())
                    {
                        if (!string.IsNullOrWhiteSpace(kv.Value) && headerSet.Contains(kv.Value))
                        {
                            matchedClaimCols[kv.Key] = ResolveHeaderExactName(headers, kv.Value);
                        }
                    }

                    var matched = new ImportMappingPreset
                    {
                        Name = preset.Name,
                        Scope = activeScope,
                        MachineCodeColumn = ResolveHeaderExactName(headers, preset.MachineCodeColumn),
                        TargetLabelColumn = !string.IsNullOrWhiteSpace(preset.TargetLabelColumn) && headerSet.Contains(preset.TargetLabelColumn)
                            ? ResolveHeaderExactName(headers, preset.TargetLabelColumn)
                            : null,
                        ClaimColumns = matchedClaimCols,
                        IgnoreReservedClaimValues = preset.IgnoreReservedClaimValues
                    };
                    return new SuggestedImportMapping(matched, MatchedSavedPreset: true, preset.Name);
                }
            }
        }

        // 2. 通用启发式自动匹配
        var machineCol = FindBestColumn(headers, MachineCodeColumnHints) ?? string.Empty;
        var labelCol = FindBestColumn(headers, TargetLabelColumnHints);
        if (string.Equals(labelCol, machineCol, StringComparison.OrdinalIgnoreCase))
        {
            labelCol = null;
        }

        var claimCols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (activeProfile?.ScopePresets != null
            && activeProfile.ScopePresets.TryGetValue(activeScope, out var scopePreset)
            && scopePreset.Claims != null)
        {
            foreach (var field in scopePreset.Claims)
            {
                if (string.IsNullOrWhiteSpace(field.Key)) continue;
                var hints = new List<string> { field.Key.Trim() };
                if (!string.IsNullOrWhiteSpace(field.Label))
                {
                    hints.Add(field.Label.Trim());
                }

                var hit = FindBestColumn(headers, hints);
                if (!string.IsNullOrEmpty(hit)
                    && !string.Equals(hit, machineCol, StringComparison.OrdinalIgnoreCase))
                {
                    claimCols[field.Key.Trim()] = hit;
                }
            }
        }

        return new SuggestedImportMapping(
            new ImportMappingPreset
            {
                Name = "自动匹配映射",
                Scope = activeScope,
                MachineCodeColumn = machineCol,
                TargetLabelColumn = labelCol,
                ClaimColumns = claimCols,
                IgnoreReservedClaimValues = true
            },
            MatchedSavedPreset: false,
            MatchedPresetName: null);
    }

    public static IReadOnlyList<TabularImportPreviewRow> BuildPreviewRows(
        TabularFileData table,
        ImportMappingPreset mapping,
        ScopePreset? scopePreset = null,
        IDictionary<string, string>? baseFormClaims = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(mapping);

        var schemaByKey = (scopePreset?.Claims ?? Enumerable.Empty<ClaimFieldSchema>())
            .Where(c => !string.IsNullOrWhiteSpace(c.Key))
            .ToDictionary(c => c.Key.Trim(), c => c, StringComparer.OrdinalIgnoreCase);

        var results = new List<TabularImportPreviewRow>(table.Rows.Count);
        var seenMachineCodes = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var row in table.Rows)
        {
            var label = !string.IsNullOrWhiteSpace(mapping.TargetLabelColumn)
                && row.Cells.TryGetValue(mapping.TargetLabelColumn, out var rawLabel)
                ? rawLabel.Trim()
                : string.Empty;

            var code = !string.IsNullOrWhiteSpace(mapping.MachineCodeColumn)
                && row.Cells.TryGetValue(mapping.MachineCodeColumn, out var rawCode)
                ? rawCode.Trim()
                : string.Empty;

            var overrides = ExtractRowClaimOverrides(row, mapping, schemaByKey);

            if (string.IsNullOrEmpty(code))
            {
                results.Add(new TabularImportPreviewRow(
                    row.RowNumber,
                    label,
                    string.Empty,
                    string.Empty,
                    overrides,
                    TabularImportRowStatus.SkippedEmptyMachineCode,
                    "空机器码，自动跳过",
                    IsSelectedByDefault: false));
                continue;
            }

            var detail = LicenseCore.GetSerialNoDetail(code);
            if (detail == null)
            {
                results.Add(new TabularImportPreviewRow(
                    row.RowNumber,
                    label,
                    code,
                    string.Empty,
                    overrides,
                    TabularImportRowStatus.InvalidMachineCode,
                    "机器码格式无效",
                    IsSelectedByDefault: false));
                continue;
            }

            var hash = MachineCodeBatchParser.ComputeMachineHash(detail.MachineInfo);
            if (seenMachineCodes.TryGetValue(code, out var firstRowNo))
            {
                results.Add(new TabularImportPreviewRow(
                    row.RowNumber,
                    label,
                    code,
                    hash,
                    overrides,
                    TabularImportRowStatus.DuplicateMachineCode,
                    $"与第 {firstRowNo} 行重复，自动跳过",
                    IsSelectedByDefault: false));
                continue;
            }

            seenMachineCodes[code] = row.RowNumber;

            // 合并公共表单兜底参数 + 表格单行覆写，在预览阶段直接执行完整参数校验
            var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (baseFormClaims != null)
            {
                foreach (var kv in baseFormClaims)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        merged[kv.Key.Trim()] = kv.Value.Trim();
                    }
                }
            }

            foreach (var kv in overrides)
            {
                merged[kv.Key] = kv.Value;
            }

            var validation = ClaimsSchemaEngine.ValidateAndBuild(scopePreset, merged);
            if (!validation.IsValid)
            {
                var firstError = validation.Errors[0].Message;
                results.Add(new TabularImportPreviewRow(
                    row.RowNumber,
                    label,
                    code,
                    hash,
                    overrides,
                    TabularImportRowStatus.InvalidClaims,
                    firstError,
                    IsSelectedByDefault: false,
                    EffectiveClaims: merged));
                continue;
            }

            results.Add(new TabularImportPreviewRow(
                row.RowNumber,
                label,
                code,
                hash,
                overrides,
                TabularImportRowStatus.Ready,
                $"硬件 {detail.Components.Count} 项",
                IsSelectedByDefault: true,
                EffectiveClaims: validation.Claims));
        }

        return results;
    }

    private static Dictionary<string, string> ExtractRowClaimOverrides(
        TabularSourceRow row,
        ImportMappingPreset mapping,
        Dictionary<string, ClaimFieldSchema> schemaByKey)
    {
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (mapping.ClaimColumns == null)
        {
            return overrides;
        }

        foreach (var (claimKey, colName) in mapping.ClaimColumns)
        {
            if (string.IsNullOrWhiteSpace(claimKey) || string.IsNullOrWhiteSpace(colName))
            {
                continue;
            }

            if (!row.Cells.TryGetValue(colName, out var rawVal))
            {
                continue;
            }

            var val = rawVal.Trim();
            if (string.IsNullOrEmpty(val))
            {
                continue;
            }

            if (mapping.IgnoreReservedClaimValues
                && schemaByKey.TryGetValue(claimKey.Trim(), out var schema)
                && schema.ReservedValues != null
                && schema.ReservedValues.Any(r => string.Equals(r, val, StringComparison.OrdinalIgnoreCase)))
            {
                // 表格中导出的系统保留字（如 default / universal）忽略，回退客户/方案默认值或不锁定。
                continue;
            }

            overrides[claimKey.Trim()] = val;
        }

        return overrides;
    }

    private static Dictionary<string, string> ToStringDictionary(object rowObj)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (rowObj is IDictionary<string, object> dict)
        {
            foreach (var kv in dict)
            {
                map[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
        }

        return map;
    }

    private static string? FindBestColumn(IReadOnlyList<string> headers, IEnumerable<string> hints)
    {
        foreach (var hint in hints)
        {
            var exact = headers.FirstOrDefault(h => string.Equals(h.Trim(), hint, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
        }

        foreach (var hint in hints)
        {
            var partial = headers.FirstOrDefault(h => h.Contains(hint, StringComparison.OrdinalIgnoreCase));
            if (partial != null) return partial;
        }

        return null;
    }

    private static string ResolveHeaderExactName(IReadOnlyList<string> headers, string target)
        => headers.FirstOrDefault(h => string.Equals(h, target, StringComparison.OrdinalIgnoreCase)) ?? target;
}
