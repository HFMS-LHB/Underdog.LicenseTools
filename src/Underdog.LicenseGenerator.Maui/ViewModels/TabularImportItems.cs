using CommunityToolkit.Mvvm.ComponentModel;
using Underdog.LicenseGenerator.Core.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

/// <summary>
/// 表格导入列映射中的单条参数映射行。
/// </summary>
public partial class TabularClaimColumnMappingItem : ObservableObject
{
    public const string NoneOption = "不映射（用默认值）";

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
/// 表格批量导入预览列表中的单行设备项（直接展示合并后的最终生效参数及校验状态）。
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
            ? (string.IsNullOrWhiteSpace(row.MachineCode) ? "（空机器码）" : row.MachineCode[..Math.Min(22, row.MachineCode.Length)] + "…")
            : row.TargetLabel;
        StatusBadgeText = row.Status switch
        {
            TabularImportRowStatus.Ready => "就绪",
            TabularImportRowStatus.SkippedEmptyMachineCode => "空码跳过",
            TabularImportRowStatus.DuplicateMachineCode => "重复跳过",
            TabularImportRowStatus.InvalidClaims => "参数有误",
            _ => "格式无效",
        };

        if (row.Status == TabularImportRowStatus.Ready)
        {
            var effective = row.EffectiveClaims ?? row.ClaimOverrides;
            DetailText = effective.Count > 0
                ? string.Join(" · ", effective.Select(kv => $"{kv.Key}={kv.Value}"))
                : row.StatusMessage;
        }
        else
        {
            DetailText = row.StatusMessage;
        }
    }

    public TabularImportPreviewRow Row { get; }
    public bool IsReady => Row.Status == TabularImportRowStatus.Ready;
    public bool IsInvalid => Row.Status is TabularImportRowStatus.InvalidMachineCode or TabularImportRowStatus.InvalidClaims;
    public bool IsSkipped => Row.Status is TabularImportRowStatus.SkippedEmptyMachineCode or TabularImportRowStatus.DuplicateMachineCode;

    public string RowBadgeText { get; }
    public string TitleText { get; }
    public string StatusBadgeText { get; }
    public string DetailText { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value) => _onSelectionChanged();
}

/// <summary>
/// 批量续期清单中的单台设备展示项：每台独立保留原始客户、参数与顺延日期。
/// </summary>
public partial class RenewalDeviceListItem : ObservableObject
{
    public RenewalDeviceListItem(RenewalDevicePlan plan)
    {
        Plan = plan;
        var label = string.IsNullOrWhiteSpace(plan.TargetLabel)
            ? plan.MachineCode[..Math.Min(22, plan.MachineCode.Length)] + "…"
            : plan.TargetLabel;
        var customer = string.IsNullOrWhiteSpace(plan.CustomerName) ? "未命名客户" : plan.CustomerName;
        TitleText = $"{customer} · {label}";
        ClaimsText = plan.OriginalClaims.Count == 0
            ? "无扩展参数"
            : string.Join(" · ", plan.OriginalClaims.Select(kv => $"{kv.Key}={kv.Value}"));
        RefreshDates(isPermanent: false);
    }

    public RenewalDevicePlan Plan { get; }
    public string TitleText { get; }
    public string ClaimsText { get; }

    [ObservableProperty]
    public partial string DateChangeText { get; set; } = string.Empty;

    public void RefreshDates(bool isPermanent)
    {
        var prior = Plan.PriorEndDate.HasValue ? Plan.PriorEndDate.Value.ToString("yyyy-MM-dd") : "无";
        DateChangeText = isPermanent
            ? $"原到期 {prior} → 永久正式"
            : $"原到期 {prior} → {Plan.NewStartDate:yyyy-MM-dd} ~ {Plan.NewEndDate:yyyy-MM-dd}";
    }
}
