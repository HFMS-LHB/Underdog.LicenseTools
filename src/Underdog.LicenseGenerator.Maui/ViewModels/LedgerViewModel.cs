using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Core.Storage;
using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed record LedgerFilterOption(string Key, string Label);

public partial class LedgerRecordItem : ObservableObject
{
    private readonly Action? _onCheckedChanged;

    public LedgerRecordItem(
        IssuanceRecord record,
        LedgerExpiryState expiryState,
        int? remainingDays,
        int historyCount = 1,
        Action? onCheckedChanged = null)
    {
        Record = record;
        ExpiryState = expiryState;
        RemainingDays = remainingDays;
        HistoryCount = historyCount;
        _onCheckedChanged = onCheckedChanged;

        TitleText = BuildTitle(record);
        SubtitleText = BuildSubtitle(record);
        ValidityText = record.IsPermanent || !record.EndTimeUtc.HasValue
            ? "永久有效"
            : $"{record.StartTimeUtc.ToLocalTime():yyyy-MM-dd} ~ {record.EndTimeUtc.Value.ToLocalTime():yyyy-MM-dd}";
        IssuedAtText = $"签发于 {record.IssuedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}";
        ClaimsSummary = record.Claims.Count == 0
            ? string.Empty
            : string.Join(" · ", record.Claims.Take(3).Select(kv => $"{kv.Key}={kv.Value}"))
              + (record.Claims.Count > 3 ? $" 等 {record.Claims.Count} 项" : string.Empty);

        ExpiryBadgeText = expiryState switch
        {
            LedgerExpiryState.Permanent => "永久正式",
            LedgerExpiryState.Expired => "已过期",
            LedgerExpiryState.ExpiringSoon => remainingDays.HasValue ? $"剩 {remainingDays.Value} 天" : "即将到期",
            _ => remainingDays.HasValue ? $"有效（剩 {remainingDays.Value} 天）" : "有效",
        };
        HistoryCountText = historyCount > 1 ? $"共 {historyCount} 笔历史" : string.Empty;
    }

    public IssuanceRecord Record { get; }
    public LedgerExpiryState ExpiryState { get; }
    public int? RemainingDays { get; }
    public int HistoryCount { get; }

    public Guid Id => Record.Id;
    public string TitleText { get; }
    public string SubtitleText { get; }
    public string ValidityText { get; }
    public string IssuedAtText { get; }
    public string ClaimsSummary { get; }
    public bool HasClaimsSummary => !string.IsNullOrEmpty(ClaimsSummary);
    public string ExpiryBadgeText { get; }
    public string HistoryCountText { get; }
    public bool HasHistoryCount => HistoryCount > 1;

    public bool IsExpired => ExpiryState == LedgerExpiryState.Expired;
    public bool IsExpiringSoon => ExpiryState == LedgerExpiryState.ExpiringSoon;
    public bool IsPermanent => ExpiryState == LedgerExpiryState.Permanent;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value) => _onCheckedChanged?.Invoke();

    private static string BuildTitle(IssuanceRecord r)
    {
        var customer = string.IsNullOrWhiteSpace(r.CustomerName) ? "未命名客户" : r.CustomerName.Trim();
        var label = string.IsNullOrWhiteSpace(r.TargetLabel) ? string.Empty : $" · {r.TargetLabel.Trim()}";
        return customer + label;
    }

    private static string BuildSubtitle(IssuanceRecord r)
    {
        var product = string.IsNullOrWhiteSpace(r.ProductCode) ? "通用产品" : r.ProductCode.Trim();
        var scopeLabel = r.Scope switch
        {
            LicenseScopes.Server => "服务端",
            LicenseScopes.Device => "设备端",
            _ => "单机",
        };
        var typeLabel = string.Equals(r.LicenseType, LicenseTypes.Trial, StringComparison.OrdinalIgnoreCase) ? "试用" : "正式";
        return $"{product} · {scopeLabel} · {typeLabel}";
    }
}

public partial class LedgerViewModel : ViewModelBase
{
    private readonly ILedgerStore _ledgerStore;
    private readonly IBackupCoordinator _backupCoordinator;
    private readonly IFileService _files;

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }
    private readonly LicenseWorkspace _workspace;

    private List<IssuanceRecord> _allRecords = new();
    private bool _suppressFilterReload;

    public LedgerViewModel(
        ILedgerStore ledgerStore,
        IBackupCoordinator backupCoordinator,
        IFileService files,
        LicenseWorkspace workspace)
    {
        _ledgerStore = ledgerStore;
        _backupCoordinator = backupCoordinator;
        _files = files;
        _workspace = workspace;

        ActiveView = "timeline";
        ExpiryFilter = "all";
        SearchText = string.Empty;
        DetailClaimsText = string.Empty;
        DetailHardwareText = string.Empty;
        DetailLicenseToken = string.Empty;
    }

    public ObservableCollection<LedgerRecordItem> VisibleItems { get; } = new();
    public ObservableCollection<LedgerFilterOption> ProductFilterOptions { get; } = new();
    public ObservableCollection<LedgerFilterOption> CustomerFilterOptions { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimelineView))]
    [NotifyPropertyChangedFor(nameof(IsDeviceView))]
    public partial string ActiveView { get; set; }

    public bool IsTimelineView => ActiveView == "timeline";
    public bool IsDeviceView => ActiveView == "devices";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll))]
    [NotifyPropertyChangedFor(nameof(IsFilterExpiring))]
    [NotifyPropertyChangedFor(nameof(IsFilterExpired))]
    [NotifyPropertyChangedFor(nameof(IsFilterPermanent))]
    public partial string ExpiryFilter { get; set; }

    public bool IsFilterAll => ExpiryFilter == "all";
    public bool IsFilterExpiring => ExpiryFilter == "expiring";
    public bool IsFilterExpired => ExpiryFilter == "expired";
    public bool IsFilterPermanent => ExpiryFilter == "permanent";

    [ObservableProperty]
    public partial string SearchText { get; set; }

    [ObservableProperty]
    public partial LedgerFilterOption? SelectedProductFilter { get; set; }

    [ObservableProperty]
    public partial LedgerFilterOption? SelectedCustomerFilter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRecord))]
    [NotifyPropertyChangedFor(nameof(DetailTitle))]
    [NotifyPropertyChangedFor(nameof(DetailMetaSummary))]
    [NotifyPropertyChangedFor(nameof(DetailKeySummary))]
    [NotifyPropertyChangedFor(nameof(DetailValiditySummary))]
    [NotifyPropertyChangedFor(nameof(DetailLicenseId))]
    public partial LedgerRecordItem? SelectedItem { get; set; }

    public bool HasSelectedRecord => SelectedItem != null;
    public bool HasAnyVisibleItems => VisibleItems.Count > 0;

    public int CheckedDeviceCount => IsDeviceView ? VisibleItems.Count(i => i.IsChecked) : 0;
    public bool HasCheckedDevices => CheckedDeviceCount > 0;
    public string BatchRenewButtonText => $"批量续期选中 ({CheckedDeviceCount}) →";

    [ObservableProperty]
    public partial string HeaderSummaryText { get; set; } = "暂无签发记录";

    [ObservableProperty]
    public partial string ExpiringChipText { get; set; } = "即将到期";

    [ObservableProperty]
    public partial string ExpiredChipText { get; set; } = "已过期";

    [ObservableProperty]
    public partial string DetailClaimsText { get; set; }

    [ObservableProperty]
    public partial string DetailHardwareText { get; set; }

    [ObservableProperty]
    public partial string DetailLicenseToken { get; set; }

    public string DetailTitle => SelectedItem?.TitleText ?? "请选择一条签发记录";

    public string DetailLicenseId => SelectedItem != null ? $"授权编号：{SelectedItem.Record.LicenseId}" : string.Empty;

    public string DetailMetaSummary => SelectedItem != null
        ? $"{SelectedItem.SubtitleText} · {SelectedItem.IssuedAtText}"
        : string.Empty;

    public string DetailValiditySummary => SelectedItem != null
        ? $"有效期：{SelectedItem.ValidityText}（{SelectedItem.ExpiryBadgeText}）"
        : string.Empty;

    public string DetailKeySummary
    {
        get
        {
            if (SelectedItem == null)
            {
                return string.Empty;
            }

            var r = SelectedItem.Record;
            var keyName = string.IsNullOrWhiteSpace(r.KeyName) ? "未命名/临时私钥" : r.KeyName;
            var fp = string.IsNullOrWhiteSpace(r.KeyFingerprint) ? string.Empty : $" · 指纹 {r.KeyFingerprint}";
            return $"签发密钥：{keyName}{fp}";
        }
    }

    partial void OnSearchTextChanged(string value) => RebuildVisibleItems();

    partial void OnSelectedProductFilterChanged(LedgerFilterOption? value)
    {
        if (!_suppressFilterReload) RebuildVisibleItems();
    }

    partial void OnSelectedCustomerFilterChanged(LedgerFilterOption? value)
    {
        if (!_suppressFilterReload) RebuildVisibleItems();
    }

    public async Task InitializeAsync()
    {
        try
        {
            _allRecords = (await _ledgerStore.LoadRecordsAsync()).ToList();
            RebuildFilterPickers();

            // 响应从“客户与方案”页点击“查看台账”带来的客户定向筛选
            if (!string.IsNullOrWhiteSpace(_workspace.PendingLedgerFilterCustomerName))
            {
                var targetCustomer = _workspace.PendingLedgerFilterCustomerName.Trim();
                _workspace.PendingLedgerFilterCustomerName = null;
                var matchedCust = CustomerFilterOptions.FirstOrDefault(o =>
                    string.Equals(o.Key, targetCustomer, StringComparison.OrdinalIgnoreCase));
                _suppressFilterReload = true;
                try
                {
                    SelectedProductFilter = ProductFilterOptions.FirstOrDefault();
                    SelectedCustomerFilter = matchedCust ?? CustomerFilterOptions.FirstOrDefault();
                    SearchText = matchedCust == null ? targetCustomer : string.Empty;
                    ExpiryFilter = "all";
                }
                finally
                {
                    _suppressFilterReload = false;
                }
            }

            RebuildVisibleItems();
        }
        catch (Exception ex)
        {
            SetStatus("加载签发台账失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsRefreshing)
        {
            return;
        }

        IsRefreshing = true;
        try
        {
            await InitializeAsync();
            SetStatus($"已刷新签发台账（共 {_allRecords.Count} 条记录）。", StatusKind.Info);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private void SwitchView(string? view)
    {
        if (view is "timeline" or "devices" && ActiveView != view)
        {
            ActiveView = view;
            RebuildVisibleItems();
        }
    }

    [RelayCommand]
    private void SetExpiryFilter(string? filter)
    {
        if (filter is "all" or "expiring" or "expired" or "permanent" && ExpiryFilter != filter)
        {
            ExpiryFilter = filter;
            RebuildVisibleItems();
        }
    }

    [RelayCommand]
    private void SelectItem(LedgerRecordItem? item)
    {
        if (item == null)
        {
            return;
        }

        ApplySelection(item);
    }

    [RelayCommand]
    private void ClearCheckedDevices()
    {
        foreach (var item in VisibleItems)
        {
            item.IsChecked = false;
        }

        NotifyCheckedState();
    }

    [RelayCommand]
    private async Task CopySelectedTokenAsync()
    {
        if (SelectedItem == null || string.IsNullOrWhiteSpace(SelectedItem.Record.LicenseToken))
        {
            SetStatus("当前记录没有可复制的授权码。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(SelectedItem.Record.LicenseToken);
        SetStatus("已复制授权码", StatusKind.Success);
    }

    [RelayCommand]
    private async Task ExportSelectedTokenAsync()
    {
        if (SelectedItem == null || string.IsNullOrWhiteSpace(SelectedItem.Record.LicenseToken))
        {
            SetStatus("当前记录没有可导出的授权码。", StatusKind.Warning);
            return;
        }

        try
        {
            var r = SelectedItem.Record;
            var suggestedName = LicenseDeliveryPackager.BuildDefaultFileName(
                r.CustomerName,
                r.ProductCode,
                r.Scope,
                count: 1,
                singleTargetLabel: r.TargetLabel,
                extension: ".lic",
                date: r.IssuedAtUtc.ToLocalTime().Date);
            var saved = await _files.SaveTextFileAsync(suggestedName, r.LicenseToken, "授权文件", ".lic");
            if (saved != null)
            {
                SetStatus(
                    OperatingSystem.IsWindows() ? $"已保存历史授权文件：{saved}" : $"已导出历史授权文件：{suggestedName}",
                    StatusKind.Success);
            }
        }
        catch (Exception ex)
        {
            SetStatus("导出授权文件失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private Task RenewSelectedAsync()
        => SelectedItem != null ? RenewRecordsAsync(new[] { SelectedItem.Record }) : Task.CompletedTask;

    [RelayCommand]
    private Task RenewItemAsync(LedgerRecordItem? item)
        => item != null ? RenewRecordsAsync(new[] { item.Record }) : Task.CompletedTask;

    [RelayCommand]
    private async Task BatchRenewCheckedAsync()
    {
        var checkedRecords = VisibleItems
            .Where(i => i.IsChecked)
            .Select(i => i.Record)
            .ToList();

        if (checkedRecords.Count == 0)
        {
            SetStatus("请先勾选需要续期的设备", StatusKind.Warning);
            return;
        }

        await RenewRecordsAsync(checkedRecords);
    }

    [RelayCommand]
    private async Task IssueNewDeviceFromSelectedAsync()
    {
        if (SelectedItem == null)
        {
            return;
        }

        _workspace.PendingLedgerHandoff = new LedgerIssuanceHandoff(new[] { SelectedItem.Record }, IsRenewalMode: false);
        await AppShell.NavigateToSectionAsync("license");
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        if (IsBusy || SelectedItem == null)
        {
            return;
        }

        var target = SelectedItem;
        if (!await _files.ConfirmAsync(
                "删除台账记录",
                $"确定删除「{target.TitleText}」的记录？\n不影响客户端已生效的授权。",
                "删除",
                "取消"))
        {
            return;
        }

        try
        {
            IsBusy = true;
            await _ledgerStore.DeleteRecordAsync(target.Id);
            _workspace.NotifyDataChanged();
            _allRecords.RemoveAll(r => r.Id == target.Id);
            RebuildFilterPickers();
            RebuildVisibleItems();
            var msg = "已删除该条签发记录";
            SetStatus(msg, StatusKind.Success);

            var backupRes = await _backupCoordinator.AutoBackupIfEnabledAsync();
            if (backupRes is { Success: false })
            {
                SetStatus($"{msg}，但自动备份失败：{backupRes.Message}", StatusKind.Warning, autoDismiss: false);
            }
        }
        catch (Exception ex)
        {
            SetStatus("删除台账记录失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RenewRecordsAsync(IReadOnlyList<IssuanceRecord> records)
    {
        var check = RenewalBatchPlanner.ValidateSelection(records);
        if (!check.IsValid)
        {
            SetStatus(check.Error ?? "所选设备无法批量续期", StatusKind.Warning);
            return;
        }

        _workspace.PendingLedgerHandoff = new LedgerIssuanceHandoff(records, IsRenewalMode: true);
        await AppShell.NavigateToSectionAsync("license");
    }

    private void RebuildFilterPickers()
    {
        var currentProd = SelectedProductFilter?.Key ?? string.Empty;
        var currentCust = SelectedCustomerFilter?.Key ?? string.Empty;

        _suppressFilterReload = true;
        try
        {
            ProductFilterOptions.Clear();
            ProductFilterOptions.Add(new LedgerFilterOption(string.Empty, "全部产品"));
            foreach (var prod in _allRecords
                .Select(r => r.ProductCode.Trim())
                .Where(p => p.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                ProductFilterOptions.Add(new LedgerFilterOption(prod, prod));
            }

            CustomerFilterOptions.Clear();
            CustomerFilterOptions.Add(new LedgerFilterOption(string.Empty, "全部客户"));
            foreach (var cust in _allRecords
                .Select(r => r.CustomerName.Trim())
                .Where(c => c.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            {
                CustomerFilterOptions.Add(new LedgerFilterOption(cust, cust));
            }

            SelectedProductFilter = ProductFilterOptions.FirstOrDefault(o => string.Equals(o.Key, currentProd, StringComparison.OrdinalIgnoreCase))
                ?? ProductFilterOptions[0];
            SelectedCustomerFilter = CustomerFilterOptions.FirstOrDefault(o => string.Equals(o.Key, currentCust, StringComparison.OrdinalIgnoreCase))
                ?? CustomerFilterOptions[0];
        }
        finally
        {
            _suppressFilterReload = false;
        }
    }

    private void RebuildVisibleItems()
    {
        var nowUtc = DateTimeOffset.UtcNow;
        var previousSelectedId = SelectedItem?.Id;

        var filteredRecords = _allRecords.Where(MatchesBaseFilters).ToList();

        // 统计与当前筛选条件和视图保持完全一致，所见即所得
        var latestAllDevices = LedgerAnalyticsService.BuildLatestDeviceSnapshots(_allRecords, nowUtc);
        HeaderSummaryText = $"{_allRecords.Count} 条记录 · {latestAllDevices.Count} 台设备";

        VisibleItems.Clear();

        if (IsDeviceView)
        {
            var snapshots = LedgerAnalyticsService.BuildLatestDeviceSnapshots(filteredRecords, nowUtc);
            var expiringCount = snapshots.Count(s => s.ExpiryState == LedgerExpiryState.ExpiringSoon);
            var expiredCount = snapshots.Count(s => s.ExpiryState == LedgerExpiryState.Expired);
            ExpiringChipText = expiringCount > 0 ? $"即将到期 ({expiringCount})" : "即将到期";
            ExpiredChipText = expiredCount > 0 ? $"已过期 ({expiredCount})" : "已过期";

            foreach (var snap in snapshots)
            {
                if (!MatchesExpiryFilter(snap.ExpiryState))
                {
                    continue;
                }

                VisibleItems.Add(new LedgerRecordItem(
                    snap.LatestRecord,
                    snap.ExpiryState,
                    snap.RemainingDays,
                    snap.HistoryCount,
                    NotifyCheckedState));
            }
        }
        else
        {
            var evaluated = filteredRecords
                .Select(rec => (Record: rec, Eval: LedgerAnalyticsService.EvaluateExpiry(rec, nowUtc)))
                .ToList();
            var expiringCount = evaluated.Count(x => x.Eval.State == LedgerExpiryState.ExpiringSoon);
            var expiredCount = evaluated.Count(x => x.Eval.State == LedgerExpiryState.Expired);
            ExpiringChipText = expiringCount > 0 ? $"即将到期 ({expiringCount})" : "即将到期";
            ExpiredChipText = expiredCount > 0 ? $"已过期 ({expiredCount})" : "已过期";

            foreach (var (rec, (state, remaining)) in evaluated)
            {
                if (!MatchesExpiryFilter(state))
                {
                    continue;
                }

                VisibleItems.Add(new LedgerRecordItem(rec, state, remaining));
            }
        }

        OnPropertyChanged(nameof(HasAnyVisibleItems));
        NotifyCheckedState();

        var toSelect = previousSelectedId.HasValue
            ? VisibleItems.FirstOrDefault(i => i.Id == previousSelectedId.Value)
            : null;
        ApplySelection(toSelect ?? VisibleItems.FirstOrDefault());
    }

    private bool MatchesBaseFilters(IssuanceRecord r)
    {
        var prodFilter = SelectedProductFilter?.Key;
        if (!string.IsNullOrEmpty(prodFilter) && !string.Equals(r.ProductCode.Trim(), prodFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var custFilter = SelectedCustomerFilter?.Key;
        if (!string.IsNullOrEmpty(custFilter) && !string.Equals(r.CustomerName.Trim(), custFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var q = (SearchText ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(q))
        {
            var hit = r.CustomerName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.ProductCode.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.TargetLabel.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.LicenseId.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Notes.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Claims.Any(kv => kv.Key.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || kv.Value.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (!hit)
            {
                return false;
            }
        }

        return true;
    }

    private bool MatchesExpiryFilter(LedgerExpiryState state)
        => ExpiryFilter switch
        {
            "expiring" => state == LedgerExpiryState.ExpiringSoon,
            "expired" => state == LedgerExpiryState.Expired,
            "permanent" => state == LedgerExpiryState.Permanent,
            _ => true,
        };

    private void ApplySelection(LedgerRecordItem? item)
    {
        foreach (var entry in VisibleItems)
        {
            entry.IsSelected = item != null && entry.Id == item.Id;
        }

        SelectedItem = item;
        if (item == null)
        {
            DetailClaimsText = string.Empty;
            DetailHardwareText = string.Empty;
            DetailLicenseToken = string.Empty;
            return;
        }

        var r = item.Record;
        DetailClaimsText = r.Claims.Count == 0
            ? "无"
            : string.Join(Environment.NewLine, r.Claims.Select(kv => $"{kv.Key} = {kv.Value}"));

        var detail = LicenseCore.GetSerialNoDetail(r.MachineCode);
        DetailHardwareText = detail != null
            ? $"参与硬件 {detail.Components.Count} 项（{detail.MatchRequirementText}）：{detail.ComponentSummary}"
            : (string.IsNullOrWhiteSpace(r.MachineCode) ? "（无机器码）" : r.MachineCode);

        DetailLicenseToken = r.LicenseToken;
    }

    private void NotifyCheckedState()
    {
        OnPropertyChanged(nameof(CheckedDeviceCount));
        OnPropertyChanged(nameof(HasCheckedDevices));
        OnPropertyChanged(nameof(BatchRenewButtonText));
    }
}
