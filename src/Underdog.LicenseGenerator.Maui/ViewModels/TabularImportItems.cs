using CommunityToolkit.Mvvm.ComponentModel;
using Underdog.LicenseGenerator.Core.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

/// <summary>
/// 表格导入列映射中的单条 Claim 映射行（将某列表头映射到指定 Claim Key）。
/// </summary>
public partial class TabularClaimColumnMappingItem : ObservableObject
{
    public const string NoneOption = "（不映射 · 使用方案/客户默认）";

    private readonly Action _onChanged;
    private bool _syncing;

    public TabularClaimColumnMappingItem(
        string claimKey,
        string displayLabel,
        string[] headerChoices,
        string? initialHeader,
        Action onChanged)
    {
        ClaimKey = claimKey;
        DisplayLabel = string.IsNullOrWhiteSpace(displayLabel) ? claimKey : $"{displayLabel} ({claimKey})";
        ColumnChoices = headerChoices;
        _onChanged = onChanged;

        _syncing = true;
        SelectedColumn = !string.IsNullOrWhiteSpace(initialHeader) && headerChoices.Contains(initialHeader)
            ? initialHeader
            : NoneOption;
        _syncing = false;
    }

    public string ClaimKey { get; }
    public string DisplayLabel { get; }
    public string[] ColumnChoices { get; }

    [ObservableProperty]
    public partial string? SelectedColumn { get; set; }

    public string? EffectiveColumnName =>
        string.IsNullOrWhiteSpace(SelectedColumn) || SelectedColumn == NoneOption
            ? null
            : SelectedColumn;

    partial void OnSelectedColumnChanged(string? value)
    {
        if (!_syncing)
        {
            _onChanged();
        }
    }
}

/// <summary>
/// 表格批量导入预览列表中的单行设备项。
/// </summary>
public partial class TabularPreviewRowItem : ObservableObject
{
    private readonly Action _onSelectionChanged;

    public TabularPreviewRowItem(TabularImportPreviewRow row, Action onSelectionChanged)
    {
        Row = row;
        _onSelectionChanged = onSelectionChanged;
        IsSelected = row.IsSelectedByDefault;

        RowBadgeText = $"第 {row.SourceRowNumber} 行";
        TitleText = string.IsNullOrWhiteSpace(row.TargetLabel)
            ? (string.IsNullOrWhiteSpace(row.MachineCode) ? "（无标签 / 空机器码）" : row.MachineCode[..Math.Min(22, row.MachineCode.Length)] + "…")
            : row.TargetLabel;
        StatusBadgeText = row.Status switch
        {
            TabularImportRowStatus.Ready => "就绪",
            TabularImportRowStatus.SkippedEmptyMachineCode => "空码跳过",
            TabularImportRowStatus.DuplicateMachineCode => "重复跳过",
            _ => "格式无效",
        };
        DetailText = row.ClaimOverrides.Count > 0
            ? $"{row.StatusMessage} · {string.Join(" · ", row.ClaimOverrides.Select(kv => $"{kv.Key}={kv.Value}"))}"
            : row.StatusMessage;
    }

    public TabularImportPreviewRow Row { get; }
    public bool IsReady => Row.Status == TabularImportRowStatus.Ready;
    public bool IsInvalid => Row.Status == TabularImportRowStatus.InvalidMachineCode;
    public bool IsSkipped => Row.Status is TabularImportRowStatus.SkippedEmptyMachineCode or TabularImportRowStatus.DuplicateMachineCode;

    public string RowBadgeText { get; }
    public string TitleText { get; }
    public string StatusBadgeText { get; }
    public string DetailText { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value) => _onSelectionChanged();
}
