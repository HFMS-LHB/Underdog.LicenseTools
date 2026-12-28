using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Core.Storage;
using Underdog.LicenseGenerator.Maui.Services;
using Underdog.LicenseSigning;

using Signer = Underdog.LicenseSigning.LicenseSigner;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed record NamedOption(string Value, string Label);

public partial class LicenseViewModel : ViewModelBase
{
    private const string LicenseFileName = "license.lic";

    private static readonly NamedOption OfficialTypeOption = new(LicenseTypes.Official, "正式授权");
    private static readonly NamedOption TrialTypeOption = new(LicenseTypes.Trial, "试用授权");

    private readonly IFileService _files;
    private readonly IKeyStore _keyStore;
    private readonly IProductProfileStore _profileStore;
    private readonly ICustomerStore _customerStore;
    private readonly ILedgerStore _ledgerStore;
    private readonly IBackupCoordinator _backupCoordinator;
    private readonly IPreferenceStore _preferences;
    private readonly WorkspaceInitializer _workspaceInitializer;

    private List<KeyRecord> _allKeyRecords = new();
    private List<IssuedLicenseArtifact> _lastIssuedArtifacts = new();
    private List<RenewalDevicePlan> _renewalPlans = new();

    private byte[]? _importedTableBytes;
    private TabularFileData? _importedTableData;
    private long _lastSyncedDataVersion = -1;

    private bool _initialized;
    private bool _directoryRestoredOnce;
    private bool _syncingOptionSelection;
    private bool _syncingWarnDays;
    private bool _syncingClaimsText;
    private bool _suppressKeySelectionApply;
    private bool _suppressProfileSelectionApply;
    private bool _suppressCustomerSelectionApply;
    private bool _suppressScopeClaimRebuild;
    private bool _suppressTableMappingRebuild;
    private bool _suppressRenewalDateOverwrite;
    private bool _applyingKeyRecord;

    public LicenseViewModel(
        IFileService files,
        IKeyStore keyStore,
        IProductProfileStore profileStore,
        ICustomerStore customerStore,
        ILedgerStore ledgerStore,
        IBackupCoordinator backupCoordinator,
        IPreferenceStore preferences,
        WorkspaceInitializer workspaceInitializer,
        LicenseWorkspace workspace)
    {
        _files = files;
        _keyStore = keyStore;
        _profileStore = profileStore;
        _customerStore = customerStore;
        _ledgerStore = ledgerStore;
        _backupCoordinator = backupCoordinator;
        _preferences = preferences;
        _workspaceInitializer = workspaceInitializer;
        Workspace = workspace;

        LicenseTypeOptions = new ObservableCollection<NamedOption> { OfficialTypeOption, TrialTypeOption };
        SelectedLicenseTypeOption = OfficialTypeOption;
        WarnDaysText = Workspace.WarnDays.ToString(CultureInfo.InvariantCulture);

        MachineCodeSummary = string.Empty;
        InvalidLinesDetail = string.Empty;
        DuplicateWarningText = string.Empty;
        ClaimsHeaderText = "扩展参数（可选）";
        ClaimsValidationHint = string.Empty;
        WarnDaysError = string.Empty;
        LicenseOutputBadge = "尚未生成";
        VerificationReport = string.Empty;
        VerificationSummaryText = string.Empty;
        RenewalBannerText = string.Empty;

        Workspace.PropertyChanged += OnWorkspacePropertyChanged;
        RefreshAllDerivedState();
    }

    protected override void OnBusyStateChanged(bool isBusy)
    {
        OnPropertyChanged(nameof(CanGenerateLicense));
    }

    public LicenseWorkspace Workspace { get; }

    public ObservableCollection<KeyRecord> SigningKeyRecords { get; } = new();
    public ObservableCollection<ProfilePickerOption> ProfileOptions { get; } = new();
    public ObservableCollection<CustomerPickerOption> CustomerOptions { get; } = new();
    public ObservableCollection<HardwareFactorItem> HardwareFactors { get; } = new();
    public ObservableCollection<StructuredClaimFieldItem> StructuredClaimFields { get; } = new();
    public ObservableCollection<CustomClaimEntryItem> CustomClaimEntries { get; } = new();
    public ObservableCollection<string> TableSheetNames { get; } = new();
    public ObservableCollection<string> TableMachineColumnOptions { get; } = new();
    public ObservableCollection<string> TableOptionalColumnOptions { get; } = new();
    public ObservableCollection<TabularClaimColumnMappingItem> TableClaimMappings { get; } = new();
    public ObservableCollection<TabularPreviewRowItem> TablePreviewRows { get; } = new();
    public ObservableCollection<RenewalDeviceListItem> RenewalDeviceItems { get; } = new();
    public ObservableCollection<NamedOption> LicenseTypeOptions { get; }

    // ==================== 产品与客户上下文 ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKeyProfileMismatch))]
    [NotifyPropertyChangedFor(nameof(KeyProfileMismatchText))]
    public partial KeyRecord? SelectedKeyRecord { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveProductProfile))]
    [NotifyPropertyChangedFor(nameof(HasActiveProductProfile))]
    [NotifyPropertyChangedFor(nameof(IsFreeProductMode))]
    [NotifyPropertyChangedFor(nameof(ActiveProductCodeBadgeText))]
    [NotifyPropertyChangedFor(nameof(HasKeyProfileMismatch))]
    [NotifyPropertyChangedFor(nameof(KeyProfileMismatchText))]
    public partial ProfilePickerOption? SelectedProfileOption { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveCustomer))]
    [NotifyPropertyChangedFor(nameof(IsManualCustomerMode))]
    public partial CustomerPickerOption? SelectedCustomerOption { get; set; }

    public ProductProfile? ActiveProductProfile => SelectedProfileOption?.Profile;

    public bool HasActiveProductProfile => ActiveProductProfile != null;

    public bool IsFreeProductMode => ActiveProductProfile == null;

    public string ActiveProductCodeBadgeText => ActiveProductProfile != null
        ? $"产品标识：{ActiveProductProfile.ProductCode}"
        : string.Empty;

    public CustomerRecord? ActiveCustomer => SelectedCustomerOption?.Customer;

    public bool IsManualCustomerMode => IsNotBatchRenewalListMode && ActiveCustomer == null;

    private ScopePreset? ActiveScopePreset
    {
        get
        {
            var profile = ActiveProductProfile;
            if (profile?.ScopePresets == null)
            {
                return null;
            }

            return profile.ScopePresets.TryGetValue(Workspace.Scope, out var preset) ? preset : null;
        }
    }

    public bool HasKeyProfileMismatch
    {
        get
        {
            var expectedKeyId = ActiveProductProfile?.DefaultKeyId;
            if (!expectedKeyId.HasValue)
            {
                return false;
            }

            return !Workspace.ActiveKeyId.HasValue || Workspace.ActiveKeyId.Value != expectedKeyId.Value;
        }
    }

    public string KeyProfileMismatchText => HasKeyProfileMismatch ? "⚠ 当前密钥与方案默认不一致" : string.Empty;

    // ==================== 场景与授权策略（严格对齐产品方案） ====================

    public bool ShowStandaloneScopeButton
        => !HasActiveProductProfile || ActiveProductProfile!.ScopePresets.ContainsKey(LicenseScopes.Standalone);

    public bool ShowServerScopeButton
        => !HasActiveProductProfile || ActiveProductProfile!.ScopePresets.ContainsKey(LicenseScopes.Server);

    public bool ShowDeviceScopeButton
        => !HasActiveProductProfile || ActiveProductProfile!.ScopePresets.ContainsKey(LicenseScopes.Device);

    private int EnabledScopeCount =>
        (ShowStandaloneScopeButton ? 1 : 0)
        + (ShowServerScopeButton ? 1 : 0)
        + (ShowDeviceScopeButton ? 1 : 0);

    public bool IsScopeLockedSingle => IsBatchRenewalListMode || (HasActiveProductProfile && EnabledScopeCount <= 1);

    public bool IsScopeSelectable => !IsScopeLockedSingle;

    public string ActiveScopeDisplayText => Workspace.Scope switch
    {
        LicenseScopes.Server => "C/S 服务端",
        LicenseScopes.Device => "C/S 设备端",
        _ => "单机软件",
    };

    public bool IsStandaloneTemplate => string.Equals(Workspace.Scope, LicenseScopes.Standalone, StringComparison.OrdinalIgnoreCase);
    public bool IsServerTemplate => string.Equals(Workspace.Scope, LicenseScopes.Server, StringComparison.OrdinalIgnoreCase);
    public bool IsDeviceTemplate => string.Equals(Workspace.Scope, LicenseScopes.Device, StringComparison.OrdinalIgnoreCase);

    public bool IsOfficialTypeAllowed => ActiveScopePreset?.AllowsOfficial() ?? true;

    public bool IsTrialTypeAllowed => ActiveScopePreset?.AllowsTrial() ?? true;

    public bool IsLicenseTypeLockedByProfile => ActiveScopePreset?.IsLicenseTypeLocked() ?? false;

    public bool IsLicenseTypeEditable => !IsLicenseTypeLockedByProfile;

    public bool IsPermanentOptionAllowed => IsOfficialTypeAllowed;

    [ObservableProperty]
    public partial NamedOption SelectedLicenseTypeOption { get; set; }

    [ObservableProperty]
    public partial string WarnDaysText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnDaysError))]
    [NotifyPropertyChangedFor(nameof(CanGenerateLicense))]
    public partial string WarnDaysError { get; set; }

    public bool HasWarnDaysError => !string.IsNullOrWhiteSpace(WarnDaysError);

    // ==================== 目标模式（文本 / 表格 / 批量续期清单 三态互斥） ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTextInputMode))]
    [NotifyPropertyChangedFor(nameof(IsBatchRenewalListMode))]
    [NotifyPropertyChangedFor(nameof(IsNotBatchRenewalListMode))]
    [NotifyPropertyChangedFor(nameof(Step1TitleText))]
    [NotifyPropertyChangedFor(nameof(ShowTextClearButton))]
    [NotifyPropertyChangedFor(nameof(ShowTextDeduplicateButton))]
    [NotifyPropertyChangedFor(nameof(IsScopeLockedSingle))]
    [NotifyPropertyChangedFor(nameof(IsScopeSelectable))]
    [NotifyPropertyChangedFor(nameof(IsTargetReady))]
    [NotifyPropertyChangedFor(nameof(HasTargetError))]
    [NotifyPropertyChangedFor(nameof(ChecklistMachineText))]
    [NotifyPropertyChangedFor(nameof(GenerateButtonText))]
    [NotifyPropertyChangedFor(nameof(CanGenerateLicense))]
    public partial bool IsRenewalMode { get; set; }

    [ObservableProperty]
    public partial string RenewalBannerText { get; set; }

    public bool IsBatchRenewalListMode => IsRenewalMode && _renewalPlans.Count > 1;

    public bool IsNotBatchRenewalListMode => !IsBatchRenewalListMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTextInputMode))]
    [NotifyPropertyChangedFor(nameof(Step1TitleText))]
    [NotifyPropertyChangedFor(nameof(ShowTextClearButton))]
    [NotifyPropertyChangedFor(nameof(ShowTextDeduplicateButton))]
    [NotifyPropertyChangedFor(nameof(IsTargetReady))]
    [NotifyPropertyChangedFor(nameof(HasTargetError))]
    [NotifyPropertyChangedFor(nameof(ChecklistMachineText))]
    [NotifyPropertyChangedFor(nameof(GenerateButtonText))]
    [NotifyPropertyChangedFor(nameof(CanGenerateLicense))]
    public partial bool IsTableImportActive { get; set; }

    public bool IsTextInputMode => !IsTableImportActive && !IsBatchRenewalListMode;

    public string Step1TitleText => IsBatchRenewalListMode
        ? $"待续期设备（{_renewalPlans.Count} 台）"
        : (IsTableImportActive ? "批量表格导入" : "目标机器码");

    public bool ShowTextClearButton => IsTextInputMode && HasSerialNo;

    public bool ShowTextDeduplicateButton => IsTextInputMode && HasDuplicateMachineCodes;

    // ==================== 机器码文本状态 ====================

    [ObservableProperty]
    public partial string MachineCodeSummary { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInvalidLinesDetail))]
    public partial string InvalidLinesDetail { get; set; }

    public bool HasInvalidLinesDetail => !string.IsNullOrWhiteSpace(InvalidLinesDetail);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDuplicateMachineCodes))]
    [NotifyPropertyChangedFor(nameof(ShowTextDeduplicateButton))]
    public partial int DuplicateMachineCodeCount { get; set; }

    public bool HasDuplicateMachineCodes => DuplicateMachineCodeCount > 0;

    [ObservableProperty]
    public partial string DuplicateWarningText { get; set; }

    [ObservableProperty]
    public partial bool HasSingleMachineDetail { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MachineDetailToggleText))]
    public partial bool IsMachineDetailExpanded { get; set; }

    public string MachineDetailToggleText => IsMachineDetailExpanded
        ? "收起硬件因子明细 ▲"
        : "查看硬件因子明细 ▼";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetError))]
    public partial bool HasMachineCodeError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTargetReady))]
    [NotifyPropertyChangedFor(nameof(CanGenerateLicense))]
    public partial bool IsMachineCodeReady { get; set; }

    [ObservableProperty]
    public partial int ValidMachineCodeCount { get; set; }

    [ObservableProperty]
    public partial int InvalidMachineCodeCount { get; set; }

    // ==================== 表格导入状态 ====================

    [ObservableProperty]
    public partial string TableFileName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TableImportSummary { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TableMappingToggleText))]
    public partial bool IsTableMappingExpanded { get; set; } = true;

    public string TableMappingToggleText => IsTableMappingExpanded ? "收起列映射 ▲" : "展开列映射 ▼";

    public bool HasMultipleTableSheets => TableSheetNames.Count > 1;

    public bool HasTableClaimMappings => TableClaimMappings.Count > 0;

    [ObservableProperty]
    public partial string? SelectedTableSheetName { get; set; }

    [ObservableProperty]
    public partial string? SelectedTableMachineColumn { get; set; }

    [ObservableProperty]
    public partial string? SelectedTableLabelColumn { get; set; }

    [ObservableProperty]
    public partial bool IgnoreReservedTableClaimValues { get; set; } = true;

    public int SelectedTableReadyCount => TablePreviewRows.Count(r => r.IsSelected && r.IsReady);

    // ==================== 密钥与扩展参数状态 ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyAdvancedToggleText))]
    public partial bool IsKeyAdvancedExpanded { get; set; }

    public string KeyAdvancedToggleText => IsKeyAdvancedExpanded
        ? "收起高级设置 ▲"
        : "展开高级设置 ▼";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClaimsToggleText))]
    public partial bool IsClaimsExpanded { get; set; }

    public string ClaimsToggleText => IsClaimsExpanded ? "收起 ▲" : "展开 ▼";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRawClaimsMode))]
    [NotifyPropertyChangedFor(nameof(ClaimsModeToggleText))]
    public partial bool IsStructuredClaimsMode { get; set; }

    public bool IsRawClaimsMode => !IsStructuredClaimsMode;

    public string ClaimsModeToggleText => IsStructuredClaimsMode ? "文本模式" : "表单模式";

    [ObservableProperty]
    public partial string ClaimsHeaderText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClaimsWarning))]
    public partial string ClaimsValidationHint { get; set; }

    public bool HasClaimsWarning => !string.IsNullOrWhiteSpace(ClaimsValidationHint);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerateLicense))]
    public partial bool HasClaimsBlockingError { get; set; }

    [ObservableProperty]
    public partial string ActiveDurationKey { get; set; } = "12";

    public bool IsDuration1 => ActiveDurationKey == "1";
    public bool IsDuration2 => ActiveDurationKey == "2";
    public bool IsDuration3 => ActiveDurationKey == "3";
    public bool IsDuration6 => ActiveDurationKey == "6";
    public bool IsDuration12 => ActiveDurationKey == "12";
    public bool IsDurationPermanent => Workspace.IsPermanent || ActiveDurationKey == "permanent";

    public bool HasPrivateKey => !string.IsNullOrWhiteSpace(Workspace.PrivateKey);

    public bool HasSerialNo => !string.IsNullOrWhiteSpace(Workspace.SerialNo);

    public bool HasLicenseCode => !string.IsNullOrWhiteSpace(Workspace.LicenseCode);

    public bool HasSigningKeyRecords => SigningKeyRecords.Count > 0;

    public string ActivePrivateKeyStatusText => HasPrivateKey
        ? (string.IsNullOrWhiteSpace(Workspace.ActiveKeyName) ? "私钥就绪（临时导入）" : $"私钥就绪 · {Workspace.ActiveKeyName}")
        : "未加载签发私钥";

    public bool IsDateRangeValid => ValidityDateRules.IsDateRangeValid(Workspace.StartDate, Workspace.EndDate, Workspace.IsPermanent);

    public string DateRangeErrorText => IsDateRangeValid ? string.Empty : "终止日期不能早于起始日期";

    public bool IsTargetReady => IsBatchRenewalListMode
        ? _renewalPlans.Count > 0
        : (IsTableImportActive ? SelectedTableReadyCount > 0 : IsMachineCodeReady);

    public bool HasTargetError => !IsBatchRenewalListMode && !IsTableImportActive && HasMachineCodeError;

    public bool CanGenerateLicense =>
        IsNotBusy
        && IsTargetReady
        && HasPrivateKey
        && !HasWarnDaysError
        && IsDateRangeValid
        && (IsBatchRenewalListMode || !HasClaimsBlockingError);

    public string MobileReadySummaryText
    {
        get
        {
            if (CanGenerateLicense)
            {
                if (IsBatchRenewalListMode)
                {
                    return $"就绪 · 续期 {_renewalPlans.Count} 台";
                }

                if (IsTableImportActive)
                {
                    return $"就绪 · 表格 {SelectedTableReadyCount} 台";
                }

                return ValidMachineCodeCount > 1
                    ? $"就绪 · {ValidMachineCodeCount} 台设备"
                    : "就绪 · 1 台设备";
            }

            if (IsBusy)
            {
                return "正在签发…";
            }

            if (!HasPrivateKey)
            {
                return "未加载签发私钥";
            }

            if (!IsTargetReady)
            {
                return HasTargetError ? "机器码格式有误" : "待填入机器码";
            }

            if (!IsDateRangeValid)
            {
                return "终止日期早于起始";
            }

            if (HasWarnDaysError)
            {
                return "预警天数有误";
            }

            if (HasClaimsBlockingError)
            {
                return "扩展参数有误";
            }

            return "请检查必填项";
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(CanGenerateLicense)
            or nameof(ChecklistMachineText)
            or nameof(HasPrivateKey)
            or nameof(IsTargetReady)
            or nameof(HasTargetError)
            or nameof(IsDateRangeValid)
            or nameof(HasWarnDaysError)
            or nameof(HasClaimsBlockingError)
            or nameof(IsBusy))
        {
            OnPropertyChanged(nameof(MobileReadySummaryText));
        }
    }

    public string ChecklistMachineText
    {
        get
        {
            if (IsBatchRenewalListMode)
            {
                return $"批量续期就绪 · {_renewalPlans.Count} 台设备";
            }

            if (IsTableImportActive)
            {
                return SelectedTableReadyCount > 0
                    ? $"表格批量就绪 · 已选 {SelectedTableReadyCount} 台"
                    : "表格导入未勾选就绪设备";
            }

            return ValidMachineCodeCount == 0
                ? (InvalidMachineCodeCount > 0 ? $"机器码无效（{InvalidMachineCodeCount} 行错误）" : "待填入机器码")
                : (InvalidMachineCodeCount > 0
                    ? $"有效 {ValidMachineCodeCount} 台，{InvalidMachineCodeCount} 行无效"
                    : (ValidMachineCodeCount == 1
                        ? (DuplicateMachineCodeCount > 0 ? $"已就绪 · 1 台（{DuplicateMachineCodeCount} 条重复将去重）" : "已就绪 · 1 台")
                        : (DuplicateMachineCodeCount > 0 ? $"已就绪 · 批量 {ValidMachineCodeCount} 台（{DuplicateMachineCodeCount} 条重复）" : $"已就绪 · 批量 {ValidMachineCodeCount} 台")));
        }
    }

    public string ChecklistConfigText
    {
        get
        {
            var dateDesc = Workspace.IsPermanent
                ? "永久有效"
                : (IsBatchRenewalListMode && _renewalPlans.Any(p => p.IsExtendedFromPriorEnd)
                    ? "按各台原到期日顺延"
                    : $"{Workspace.StartDate:yyyy-MM-dd} ~ {Workspace.EndDate:yyyy-MM-dd}");
            return $"{ActiveScopeDisplayText} · {SelectedLicenseTypeOption.Label} · {dateDesc}";
        }
    }

    public string GenerateButtonText
    {
        get
        {
            var count = IsBatchRenewalListMode
                ? _renewalPlans.Count
                : (IsTableImportActive ? SelectedTableReadyCount : ValidMachineCodeCount);
            if (IsRenewalMode)
            {
                return count > 1 ? $"批量续期 {count} 台设备" : "生成续期授权";
            }

            return count > 1 ? $"批量生成 {count} 份授权" : "生成授权";
        }
    }

    [ObservableProperty]
    public partial string LicenseOutputBadge { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVerificationReport))]
    public partial string VerificationReport { get; set; }

    public bool HasVerificationReport => !string.IsNullOrWhiteSpace(VerificationReport);

    [ObservableProperty]
    public partial bool VerificationPassed { get; set; }

    [ObservableProperty]
    public partial string VerificationSummaryText { get; set; }

    [ObservableProperty]
    public partial bool SkipLedgerRecording { get; set; }

    // ==================== 属性变更钩子 ====================

    partial void OnSelectedTableSheetNameChanged(string? value)
    {
        if (_suppressTableMappingRebuild || _importedTableBytes == null || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        LoadTabularSheet(_importedTableBytes, TableFileName, value);
    }

    partial void OnSelectedTableMachineColumnChanged(string? value)
    {
        if (!_suppressTableMappingRebuild && IsTableImportActive) RebuildTablePreview();
    }

    partial void OnSelectedTableLabelColumnChanged(string? value)
    {
        if (!_suppressTableMappingRebuild && IsTableImportActive) RebuildTablePreview();
    }

    partial void OnIgnoreReservedTableClaimValuesChanged(bool value)
    {
        if (!_suppressTableMappingRebuild && IsTableImportActive) RebuildTablePreview();
    }

    partial void OnSelectedLicenseTypeOptionChanged(NamedOption value)
    {
        if (_syncingOptionSelection || value == null)
        {
            return;
        }

        if (!string.Equals(Workspace.LicenseType, value.Value, StringComparison.OrdinalIgnoreCase))
        {
            Workspace.LicenseType = value.Value;
        }

        if (string.Equals(value.Value, LicenseTypes.Trial, StringComparison.OrdinalIgnoreCase) && Workspace.IsPermanent)
        {
            Workspace.IsPermanent = false;
            SetStatus("试用授权不可设为永久", StatusKind.Info);
        }
    }

    partial void OnWarnDaysTextChanged(string value)
    {
        if (_syncingWarnDays)
        {
            return;
        }

        var trimmed = (value ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            WarnDaysError = string.Empty;
            Workspace.WarnDays = 0;
            return;
        }

        if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)
            || days < 0
            || days > 3650)
        {
            WarnDaysError = "请输入 0 到 3650 之间的整数";
            return;
        }

        WarnDaysError = string.Empty;
        if (Workspace.WarnDays != days)
        {
            Workspace.WarnDays = days;
        }
    }

    partial void OnSelectedKeyRecordChanged(KeyRecord? value)
    {
        if (_suppressKeySelectionApply || value == null)
        {
            return;
        }

        ApplyRecordForSigning(value);
    }

    partial void OnSelectedProfileOptionChanged(ProfilePickerOption? value)
    {
        if (_suppressProfileSelectionApply)
        {
            return;
        }

        ApplyProductProfile(value?.Profile, silent: false);
    }

    partial void OnSelectedCustomerOptionChanged(CustomerPickerOption? value)
    {
        if (_suppressCustomerSelectionApply)
        {
            return;
        }

        ApplyCustomer(value?.Customer, silent: false);
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LicenseWorkspace.SerialNo):
                UpdateMachineCodeState(Workspace.SerialNo);
                OnPropertyChanged(nameof(HasSerialNo));
                OnPropertyChanged(nameof(ShowTextClearButton));
                break;

            case nameof(LicenseWorkspace.PrivateKey):
                if (!_applyingKeyRecord)
                {
                    var trimmed = Workspace.PrivateKey.Trim();
                    if (Workspace.ActiveKeyId.HasValue)
                    {
                        var currentActive = SigningKeyRecords.FirstOrDefault(r => r.Id == Workspace.ActiveKeyId.Value);
                        if (currentActive == null || !string.Equals(currentActive.PrivateKey.Trim(), trimmed, StringComparison.Ordinal))
                        {
                            Workspace.ActiveKeyId = null;
                            Workspace.ActiveKeyName = string.Empty;
                            _suppressKeySelectionApply = true;
                            try
                            {
                                SelectedKeyRecord = null;
                            }
                            finally
                            {
                                _suppressKeySelectionApply = false;
                            }
                        }
                    }

                    // 手动修改私钥文本时同步重新派生校验公钥，杜绝公私钥错配
                    SyncDerivedPublicKeyForPrivateKey(trimmed);
                }

                OnPropertyChanged(nameof(HasPrivateKey));
                OnPropertyChanged(nameof(ActivePrivateKeyStatusText));
                OnPropertyChanged(nameof(HasKeyProfileMismatch));
                OnPropertyChanged(nameof(KeyProfileMismatchText));
                OnPropertyChanged(nameof(CanGenerateLicense));
                break;

            case nameof(LicenseWorkspace.ActiveKeyName):
            case nameof(LicenseWorkspace.ActiveKeyId):
                OnPropertyChanged(nameof(HasPrivateKey));
                OnPropertyChanged(nameof(ActivePrivateKeyStatusText));
                OnPropertyChanged(nameof(HasKeyProfileMismatch));
                OnPropertyChanged(nameof(KeyProfileMismatchText));
                OnPropertyChanged(nameof(CanGenerateLicense));
                break;

            case nameof(LicenseWorkspace.LicenseCode):
                OnPropertyChanged(nameof(HasLicenseCode));
                if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
                {
                    LicenseOutputBadge = "尚未生成";
                    VerificationReport = string.Empty;
                }
                break;

            case nameof(LicenseWorkspace.Scope):
                NotifyScopeAndPolicyStates();
                SyncLicenseTypeOptionsForActivePreset();
                OnPropertyChanged(nameof(ChecklistConfigText));
                if (!_suppressScopeClaimRebuild)
                {
                    ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: ActiveProductProfile != null);
                    if (IsTableImportActive && _importedTableData != null)
                    {
                        RefreshTableMappingsForActiveProfile();
                    }
                }
                break;

            case nameof(LicenseWorkspace.LicenseType):
                SyncSelectedLicenseTypeOption();
                OnPropertyChanged(nameof(ChecklistConfigText));
                break;

            case nameof(LicenseWorkspace.IsPermanent):
                if (Workspace.IsPermanent && !IsOfficialTypeAllowed)
                {
                    Workspace.IsPermanent = false;
                    return;
                }

                if (Workspace.IsPermanent && !string.Equals(Workspace.LicenseType, LicenseTypes.Official, StringComparison.OrdinalIgnoreCase))
                {
                    Workspace.LicenseType = LicenseTypes.Official;
                }

                if (IsBatchRenewalListMode && !_suppressRenewalDateOverwrite)
                {
                    RefreshRenewalItemDateDisplays();
                }

                ActiveDurationKey = Workspace.IsPermanent ? "permanent" : MatchDurationPreset();
                NotifyDurationStates();
                OnPropertyChanged(nameof(IsDateRangeValid));
                OnPropertyChanged(nameof(DateRangeErrorText));
                OnPropertyChanged(nameof(ChecklistConfigText));
                OnPropertyChanged(nameof(CanGenerateLicense));
                break;

            case nameof(LicenseWorkspace.StartDate):
            case nameof(LicenseWorkspace.EndDate):
                if (IsRenewalMode && !_suppressRenewalDateOverwrite && !Workspace.IsPermanent)
                {
                    RenewalBatchPlanner.ApplyFixedDateRange(_renewalPlans, Workspace.StartDate, Workspace.EndDate);
                    RefreshRenewalItemDateDisplays();
                }

                if (!Workspace.IsPermanent)
                {
                    ActiveDurationKey = MatchDurationPreset();
                    NotifyDurationStates();
                }

                OnPropertyChanged(nameof(IsDateRangeValid));
                OnPropertyChanged(nameof(DateRangeErrorText));
                OnPropertyChanged(nameof(ChecklistConfigText));
                OnPropertyChanged(nameof(CanGenerateLicense));
                break;

            case nameof(LicenseWorkspace.WarnDays):
                _syncingWarnDays = true;
                try
                {
                    var text = Workspace.WarnDays.ToString(CultureInfo.InvariantCulture);
                    if (WarnDaysText != text)
                    {
                        WarnDaysText = text;
                    }
                    WarnDaysError = string.Empty;
                }
                finally
                {
                    _syncingWarnDays = false;
                }
                break;

            case nameof(LicenseWorkspace.ClaimsText):
                if (!_syncingClaimsText)
                {
                    UpdateClaimsStateFromRawText(Workspace.ClaimsText);
                    if (IsTableImportActive)
                    {
                        RebuildTablePreview();
                    }
                }
                break;
        }
    }

    // ==================== 生命周期初始化与跨页同步 ====================

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            await _workspaceInitializer.EnsureInitializedAsync();

            var summary = _workspaceInitializer.LastMigrationSummary;
            if (summary != null && summary.Warnings.Count > 0)
            {
                SetStatus("旧版数据迁移提示：" + string.Join("；", summary.Warnings), StatusKind.Warning, autoDismiss: false);
            }
            else if (summary != null && (summary.MigratedKeyRecords > 0 || summary.MigratedStandalonePem))
            {
                SetStatus($"已自动迁移 {summary.MigratedKeyRecords} 条历史密钥", StatusKind.Info);
            }

            if (!Workspace.ActiveKeyId.HasValue && string.IsNullOrWhiteSpace(Workspace.PrivateKey))
            {
                var savedKeyId = await _preferences.GetAsync(PreferenceKeys.LastActiveKeyId);
                if (Guid.TryParse(savedKeyId, out var parsedId))
                {
                    Workspace.ActiveKeyId = parsedId;
                }
            }

            if (!Workspace.ActiveProductProfileId.HasValue)
            {
                var savedProfileId = await _preferences.GetAsync(PreferenceKeys.LastProductProfileId);
                if (Guid.TryParse(savedProfileId, out var parsedProfileId))
                {
                    Workspace.ActiveProductProfileId = parsedProfileId;
                }
            }

            RefreshAllDerivedState();
        }
        catch (Exception ex)
        {
            SetStatus("初始化失败：" + ex.Message, StatusKind.Error);
        }
    }

    public async Task SyncWorkspaceOnAppearingAsync()
    {
        var dataChangedExternally = _lastSyncedDataVersion != Workspace.DataVersion;
        await RefreshKeyRecordsAsync(forceRefreshPem: dataChangedExternally);
        await RefreshDirectoryContextAsync(forceRefreshActiveSelection: dataChangedExternally);
        _lastSyncedDataVersion = Workspace.DataVersion;

        // 消费来自“辅助工具 → 本机机器码”的显式带入
        if (!string.IsNullOrWhiteSpace(Workspace.PendingMachineCodeFromTool))
        {
            var code = Workspace.PendingMachineCodeFromTool.Trim();
            Workspace.PendingMachineCodeFromTool = null;
            ExitRenewalMode();
            ExitTableImport();
            Workspace.SerialNo = code;
            SetStatus("已带入本机机器码", StatusKind.Success);
        }

        // 消费来自“辅助工具 → 外部授权校验”的显式回填
        if (!string.IsNullOrWhiteSpace(Workspace.PendingReverseFillLicenseToken))
        {
            var rawToken = Workspace.PendingReverseFillLicenseToken;
            Workspace.PendingReverseFillLicenseToken = null;
            ApplyReverseParsedLicense(rawToken);
        }
    }

    private async Task RefreshKeyRecordsAsync(bool forceRefreshPem)
    {
        try
        {
            var preferredId = Workspace.ActiveKeyId;
            var records = (await _keyStore.LoadAsync()).ToList();
            _allKeyRecords = records;

            var signingList = records.Where(r => !string.IsNullOrWhiteSpace(r.PrivateKey)).ToList();

            _suppressKeySelectionApply = true;
            try
            {
                SigningKeyRecords.Clear();
                foreach (var record in signingList)
                {
                    SigningKeyRecords.Add(record);
                }

                OnPropertyChanged(nameof(HasSigningKeyRecords));

                KeyRecord? matched = null;
                if (preferredId.HasValue)
                {
                    matched = SigningKeyRecords.FirstOrDefault(r => r.Id == preferredId.Value);
                }

                if (matched == null && !string.IsNullOrWhiteSpace(Workspace.PrivateKey))
                {
                    matched = SigningKeyRecords.FirstOrDefault(r =>
                        string.Equals(r.PrivateKey.Trim(), Workspace.PrivateKey.Trim(), StringComparison.Ordinal));
                }

                if (matched != null)
                {
                    SelectedKeyRecord = matched;
                    _applyingKeyRecord = true;
                    try
                    {
                        Workspace.ActiveKeyId = matched.Id;
                        Workspace.ActiveKeyName = matched.Name;
                        if (forceRefreshPem || string.IsNullOrWhiteSpace(Workspace.PrivateKey))
                        {
                            Workspace.PrivateKey = matched.PrivateKey.Trim();
                            Workspace.PublicKey = ResolvePairedPublicKey(matched);
                        }
                    }
                    finally
                    {
                        _applyingKeyRecord = false;
                    }
                }
                else if (SigningKeyRecords.Count > 0 && string.IsNullOrWhiteSpace(Workspace.PrivateKey))
                {
                    var first = SigningKeyRecords[0];
                    SelectedKeyRecord = first;
                    ApplyRecordForSigning(first, silent: true);
                }
                else if (preferredId.HasValue && matched == null)
                {
                    // 原活跃密钥已被删除或移除了私钥，清空防继续使用旧内存私钥
                    _applyingKeyRecord = true;
                    try
                    {
                        Workspace.ActiveKeyId = null;
                        Workspace.ActiveKeyName = string.Empty;
                        Workspace.PrivateKey = string.Empty;
                        Workspace.PublicKey = string.Empty;
                    }
                    finally
                    {
                        _applyingKeyRecord = false;
                    }

                    SelectedKeyRecord = null;
                }
                else
                {
                    SelectedKeyRecord = null;
                }
            }
            finally
            {
                _suppressKeySelectionApply = false;
            }

            OnPropertyChanged(nameof(HasKeyProfileMismatch));
            OnPropertyChanged(nameof(KeyProfileMismatchText));
        }
        catch (Exception ex)
        {
            SetStatus("加载密钥失败：" + ex.Message, StatusKind.Error);
        }
    }

    private async Task RefreshDirectoryContextAsync(bool forceRefreshActiveSelection)
    {
        try
        {
            var profiles = (await _profileStore.LoadAsync()).ToList();
            var customers = (await _customerStore.LoadAsync()).ToList();

            var pendingProfileId = Workspace.PendingSelectProductProfileId;
            var pendingCustomerId = Workspace.PendingSelectCustomerId;
            Workspace.PendingSelectProductProfileId = null;
            Workspace.PendingSelectCustomerId = null;

            var previousProfileId = Workspace.ActiveProductProfileId;
            var previousCustomerId = Workspace.ActiveCustomerId;
            var targetProfileId = pendingProfileId ?? previousProfileId;
            var targetCustomerId = pendingCustomerId ?? previousCustomerId;

            _suppressProfileSelectionApply = true;
            _suppressCustomerSelectionApply = true;
            try
            {
                ProfileOptions.Clear();
                ProfileOptions.Add(new ProfilePickerOption(null, "不使用方案", null));
                foreach (var p in profiles)
                {
                    ProfileOptions.Add(new ProfilePickerOption(p.Id, $"{p.Name} ({p.ProductCode})", p));
                }

                CustomerOptions.Clear();
                CustomerOptions.Add(new CustomerPickerOption(null, "手动输入客户", null));
                foreach (var c in customers)
                {
                    CustomerOptions.Add(new CustomerPickerOption(c.Id, c.Name, c));
                }

                var matchedProfile = targetProfileId.HasValue
                    ? ProfileOptions.FirstOrDefault(o => o.ProfileId == targetProfileId.Value)
                    : null;
                SelectedProfileOption = matchedProfile ?? ProfileOptions[0];

                var matchedCustomer = targetCustomerId.HasValue
                    ? CustomerOptions.FirstOrDefault(o => o.CustomerId == targetCustomerId.Value)
                    : null;
                SelectedCustomerOption = matchedCustomer ?? CustomerOptions[0];
            }
            finally
            {
                _suppressProfileSelectionApply = false;
                _suppressCustomerSelectionApply = false;
            }

            if (pendingProfileId.HasValue && SelectedProfileOption?.Profile != null)
            {
                ExitRenewalMode();
                ApplyProductProfile(SelectedProfileOption.Profile, silent: false);
            }
            else if (!_directoryRestoredOnce)
            {
                _directoryRestoredOnce = true;
                if (SelectedProfileOption?.Profile != null)
                {
                    // 冷启动首次恢复方案时，若用户刚在密钥管理显式选了密钥，保留用户密钥选择
                    ApplyProductProfile(
                        SelectedProfileOption.Profile,
                        silent: true,
                        overrideSigningKey: !Workspace.ExplicitKeySelectedByUser);
                }
            }
            else if (forceRefreshActiveSelection)
            {
                if (SelectedProfileOption?.Profile != null)
                {
                    // 外部（方案页/云端恢复）更新了当前选中的方案：同步刷新 ProductCode、场景、策略与参数表单
                    SyncUpdatedActiveProfile(SelectedProfileOption.Profile);
                }
                else if (previousProfileId.HasValue)
                {
                    // 原选中的方案已被删除：干净退回自由模式
                    ApplyProductProfile(null, silent: true);
                }
            }

            if (pendingCustomerId.HasValue && SelectedCustomerOption?.Customer != null)
            {
                ExitRenewalMode();
                ApplyCustomer(SelectedCustomerOption.Customer, silent: false);
            }
            else if (forceRefreshActiveSelection)
            {
                if (SelectedCustomerOption?.Customer != null)
                {
                    Workspace.Customer = SelectedCustomerOption.Customer.Name;
                    if (!IsBatchRenewalListMode)
                    {
                        ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false);
                    }
                }
                else if (previousCustomerId.HasValue)
                {
                    ApplyCustomer(null, silent: true);
                }
            }

            if (Workspace.PendingLedgerHandoff is { } handoff)
            {
                Workspace.PendingLedgerHandoff = null;
                ApplyLedgerHandoff(handoff);
            }

            NotifyScopeAndPolicyStates();
            OnPropertyChanged(nameof(HasKeyProfileMismatch));
            OnPropertyChanged(nameof(KeyProfileMismatchText));
        }
        catch (Exception ex)
        {
            SetStatus("加载产品与客户失败：" + ex.Message, StatusKind.Error);
        }
    }

    private void SyncUpdatedActiveProfile(ProductProfile profile)
    {
        Workspace.ActiveProductProfileId = profile.Id;
        Workspace.Product = profile.ProductCode.Trim();

        // 若当前场景已不在方案启用的场景集合内，切到方案首个启用场景
        if (profile.ScopePresets.Count > 0 && !profile.ScopePresets.ContainsKey(Workspace.Scope))
        {
            _suppressScopeClaimRebuild = true;
            try
            {
                Workspace.Scope = profile.ScopePresets.Keys.First();
            }
            finally
            {
                _suppressScopeClaimRebuild = false;
            }
        }

        // 保留用户当前表单已填参数值，叠加重建新 Schema 表单
        var currentValues = CollectCurrentFormPairs()
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
            .GroupBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);

        NotifyScopeAndPolicyStates();
        SyncLicenseTypeOptionsForActivePreset(enforcePolicyOnly: true);

        if (!IsBatchRenewalListMode)
        {
            var merged = ClaimsSchemaEngine.MergeFourLayers(ActiveScopePreset, ActiveCustomer?.DefaultClaims, manualEntries: currentValues);
            ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false, explicitClaimsOverride: merged);
        }

        if (IsTableImportActive && _importedTableData != null)
        {
            RefreshTableMappingsForActiveProfile();
        }
    }

    private void ApplyProductProfile(ProductProfile? profile, bool silent, bool overrideSigningKey = true)
    {
        Workspace.ActiveProductProfileId = profile?.Id;
        _ = SavePreferenceSafeAsync(PreferenceKeys.LastProductProfileId, profile?.Id.ToString("D"));

        if (profile == null)
        {
            // 取消方案绑定时清空产品标识与方案绑定，防残留串单
            Workspace.Product = string.Empty;
            StructuredClaimFields.Clear();
            IsStructuredClaimsMode = false;
            NotifyScopeAndPolicyStates();
            SyncLicenseTypeOptionsForActivePreset();
            UpdateClaimsStateFromRawText(Workspace.ClaimsText);

            if (IsTableImportActive && _importedTableData != null)
            {
                RefreshTableMappingsForActiveProfile();
            }

            OnPropertyChanged(nameof(HasKeyProfileMismatch));
            OnPropertyChanged(nameof(KeyProfileMismatchText));
            if (!silent)
            {
                SetStatus("已取消方案绑定", StatusKind.Info);
            }
            return;
        }

        Workspace.Product = profile.ProductCode.Trim();

        // 若当前场景不在该方案启用的场景集合中，自动切到方案首个启用场景
        if (profile.ScopePresets.Count > 0 && !profile.ScopePresets.ContainsKey(Workspace.Scope))
        {
            _suppressScopeClaimRebuild = true;
            try
            {
                Workspace.Scope = profile.ScopePresets.Keys.First();
            }
            finally
            {
                _suppressScopeClaimRebuild = false;
            }
        }

        if (overrideSigningKey && profile.DefaultKeyId.HasValue)
        {
            var boundKey = SigningKeyRecords.FirstOrDefault(k => k.Id == profile.DefaultKeyId.Value);
            if (boundKey != null)
            {
                _suppressKeySelectionApply = true;
                try
                {
                    SelectedKeyRecord = boundKey;
                }
                finally
                {
                    _suppressKeySelectionApply = false;
                }

                ApplyRecordForSigning(boundKey, silent: true);
            }
        }

        NotifyScopeAndPolicyStates();
        ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: true);

        if (IsTableImportActive && _importedTableData != null)
        {
            RefreshTableMappingsForActiveProfile();
        }

        OnPropertyChanged(nameof(HasKeyProfileMismatch));
        OnPropertyChanged(nameof(KeyProfileMismatchText));

        if (!silent)
        {
            SetStatus($"已应用方案「{profile.Name}」", StatusKind.Success);
        }
    }

    private void ApplyCustomer(CustomerRecord? customer, bool silent)
    {
        Workspace.ActiveCustomerId = customer?.Id;
        if (customer == null)
        {
            // 取消客户绑定时同步清空客户名，并重算方案默认值以清除旧客户残留参数
            Workspace.Customer = string.Empty;
            ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false);
            if (!silent)
            {
                SetStatus("已取消客户绑定", StatusKind.Info);
            }
            return;
        }

        Workspace.Customer = customer.Name;
        ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false);

        if (!silent)
        {
            SetStatus($"已选定客户「{customer.Name}」", StatusKind.Success);
        }
    }

    private void ApplyActiveScopePresetAndRebuildClaims(bool applyScopeDefaults, IDictionary<string, string>? explicitClaimsOverride = null)
    {
        var preset = ActiveScopePreset;
        SyncLicenseTypeOptionsForActivePreset(enforcePolicyOnly: !applyScopeDefaults);

        if (applyScopeDefaults && preset != null)
        {
            Workspace.LicenseType = preset.GetEffectiveDefaultLicenseType();
            if (!preset.AllowsOfficial() && Workspace.IsPermanent)
            {
                Workspace.IsPermanent = false;
            }

            Workspace.WarnDays = Math.Clamp(preset.DefaultWarnDays, 0, 3650);
            SyncSelectedLicenseTypeOption();
        }

        var merged = explicitClaimsOverride != null
            ? new Dictionary<string, string>(explicitClaimsOverride, StringComparer.OrdinalIgnoreCase)
            : ClaimsSchemaEngine.MergeFourLayers(preset, ActiveCustomer?.DefaultClaims);

        RebuildStructuredClaimsCollections(preset, merged);

        var hasSchema = StructuredClaimFields.Count > 0;
        IsStructuredClaimsMode = hasSchema;
        if (hasSchema || merged.Count > 0)
        {
            IsClaimsExpanded = true;
        }

        SyncRawClaimsTextFromStructured();
        SyncTableMappedFlagsOnStructuredFields();
        ValidateActiveClaims();

        if (IsTableImportActive && _importedTableData != null)
        {
            RebuildTablePreview();
        }
    }

    private void SyncLicenseTypeOptionsForActivePreset(bool enforcePolicyOnly = false)
    {
        var allowOfficial = IsOfficialTypeAllowed;
        var allowTrial = IsTrialTypeAllowed;

        _syncingOptionSelection = true;
        try
        {
            LicenseTypeOptions.Clear();
            if (allowOfficial) LicenseTypeOptions.Add(OfficialTypeOption);
            if (allowTrial) LicenseTypeOptions.Add(TrialTypeOption);
            if (LicenseTypeOptions.Count == 0) LicenseTypeOptions.Add(OfficialTypeOption);
        }
        finally
        {
            _syncingOptionSelection = false;
        }

        // 若当前授权类型不被方案允许，立即修正
        if (!allowOfficial && string.Equals(Workspace.LicenseType, LicenseTypes.Official, StringComparison.OrdinalIgnoreCase))
        {
            Workspace.IsPermanent = false;
            Workspace.LicenseType = LicenseTypes.Trial;
        }
        else if (!allowTrial && string.Equals(Workspace.LicenseType, LicenseTypes.Trial, StringComparison.OrdinalIgnoreCase))
        {
            Workspace.LicenseType = LicenseTypes.Official;
        }

        if (!allowOfficial && Workspace.IsPermanent)
        {
            Workspace.IsPermanent = false;
        }

        SyncSelectedLicenseTypeOption();
        OnPropertyChanged(nameof(IsOfficialTypeAllowed));
        OnPropertyChanged(nameof(IsTrialTypeAllowed));
        OnPropertyChanged(nameof(IsLicenseTypeLockedByProfile));
        OnPropertyChanged(nameof(IsLicenseTypeEditable));
        OnPropertyChanged(nameof(IsPermanentOptionAllowed));
    }

    private void SyncSelectedLicenseTypeOption()
    {
        _syncingOptionSelection = true;
        try
        {
            var matched = LicenseTypeOptions.FirstOrDefault(o =>
                string.Equals(o.Value, Workspace.LicenseType, StringComparison.OrdinalIgnoreCase))
                ?? LicenseTypeOptions.FirstOrDefault()
                ?? OfficialTypeOption;
            if (!Equals(SelectedLicenseTypeOption, matched))
            {
                SelectedLicenseTypeOption = matched;
            }
        }
        finally
        {
            _syncingOptionSelection = false;
        }
    }

    private void NotifyScopeAndPolicyStates()
    {
        OnPropertyChanged(nameof(ShowStandaloneScopeButton));
        OnPropertyChanged(nameof(ShowServerScopeButton));
        OnPropertyChanged(nameof(ShowDeviceScopeButton));
        OnPropertyChanged(nameof(IsScopeLockedSingle));
        OnPropertyChanged(nameof(IsScopeSelectable));
        OnPropertyChanged(nameof(ActiveScopeDisplayText));
        OnPropertyChanged(nameof(IsStandaloneTemplate));
        OnPropertyChanged(nameof(IsServerTemplate));
        OnPropertyChanged(nameof(IsDeviceTemplate));
        OnPropertyChanged(nameof(IsOfficialTypeAllowed));
        OnPropertyChanged(nameof(IsTrialTypeAllowed));
        OnPropertyChanged(nameof(IsLicenseTypeLockedByProfile));
        OnPropertyChanged(nameof(IsLicenseTypeEditable));
        OnPropertyChanged(nameof(IsPermanentOptionAllowed));
    }

    private void RebuildStructuredClaimsCollections(ScopePreset? preset, IDictionary<string, string> values)
    {
        StructuredClaimFields.Clear();
        CustomClaimEntries.Clear();

        var schemaKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (preset?.Claims != null)
        {
            foreach (var field in preset.Claims)
            {
                if (string.IsNullOrWhiteSpace(field.Key))
                {
                    continue;
                }

                var key = field.Key.Trim();
                schemaKeys.Add(key);
                values.TryGetValue(key, out var val);
                StructuredClaimFields.Add(new StructuredClaimFieldItem(field, val ?? string.Empty, OnStructuredClaimChanged));
            }
        }

        foreach (var kv in values)
        {
            if (schemaKeys.Contains(kv.Key))
            {
                continue;
            }

            CustomClaimEntries.Add(new CustomClaimEntryItem(kv.Key, kv.Value, OnStructuredClaimChanged));
        }
    }

    private void OnStructuredClaimChanged()
    {
        SyncRawClaimsTextFromStructured();
        ValidateActiveClaims();
        if (IsTableImportActive && _importedTableData != null)
        {
            RebuildTablePreview();
        }
    }

    private void SyncRawClaimsTextFromStructured()
    {
        var lines = new List<string>();
        foreach (var field in StructuredClaimFields)
        {
            if (!string.IsNullOrWhiteSpace(field.Value))
            {
                lines.Add($"{field.Key}={field.Value.Trim()}");
            }
        }

        foreach (var custom in CustomClaimEntries)
        {
            var k = custom.Key.Trim();
            var v = custom.Value.Trim();
            if (!string.IsNullOrEmpty(k) || !string.IsNullOrEmpty(v))
            {
                lines.Add($"{k}={v}");
            }
        }

        _syncingClaimsText = true;
        try
        {
            Workspace.ClaimsText = string.Join(Environment.NewLine, lines);
        }
        finally
        {
            _syncingClaimsText = false;
        }
    }

    private ISet<string>? GetMappedTableClaimKeys()
    {
        if (!IsTableImportActive || TableClaimMappings.Count == 0)
        {
            return null;
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in TableClaimMappings)
        {
            if (!string.IsNullOrEmpty(item.EffectiveColumnName))
            {
                set.Add(item.ClaimKey);
            }
        }

        return set.Count > 0 ? set : null;
    }

    private void SyncTableMappedFlagsOnStructuredFields()
    {
        var mapped = GetMappedTableClaimKeys();
        foreach (var field in StructuredClaimFields)
        {
            field.IsProvidedByTableColumn = mapped != null && mapped.Contains(field.Key);
        }
    }

    private List<KeyValuePair<string, string>> CollectCurrentFormPairs()
    {
        var pairs = new List<KeyValuePair<string, string>>();
        if (IsStructuredClaimsMode)
        {
            foreach (var field in StructuredClaimFields)
            {
                pairs.Add(new KeyValuePair<string, string>(field.Key, field.Value));
            }

            foreach (var custom in CustomClaimEntries)
            {
                pairs.Add(new KeyValuePair<string, string>(custom.Key, custom.Value));
            }
        }
        else
        {
            var rawRes = ClaimsSchemaEngine.ParseRawClaimsStrict(Workspace.ClaimsText, scopePreset: null);
            foreach (var kv in rawRes.Claims)
            {
                pairs.Add(kv);
            }
        }

        return pairs;
    }

    private ClaimsBuildResult ValidateActiveClaims()
    {
        var skipRequired = GetMappedTableClaimKeys();
        SyncTableMappedFlagsOnStructuredFields();

        if (IsStructuredClaimsMode)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            foreach (var field in StructuredClaimFields)
            {
                pairs.Add(new KeyValuePair<string, string>(field.Key, field.Value));
            }

            foreach (var custom in CustomClaimEntries)
            {
                pairs.Add(new KeyValuePair<string, string>(custom.Key, custom.Value));
            }

            var result = ClaimsSchemaEngine.ValidateAndBuild(ActiveScopePreset, pairs, skipRequired);

            var errorByKey = result.Errors
                .Where(e => !string.IsNullOrEmpty(e.Key))
                .GroupBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Message, StringComparer.OrdinalIgnoreCase);

            foreach (var field in StructuredClaimFields)
            {
                field.ErrorText = errorByKey.TryGetValue(field.Key, out var msg) ? msg : string.Empty;
            }

            HasClaimsBlockingError = !result.IsValid;
            if (!result.IsValid)
            {
                ClaimsHeaderText = $"扩展参数（{result.Errors.Count} 处有误）";
                ClaimsValidationHint = "⚠ " + string.Join("；", result.Errors.Take(3).Select(e => e.Message))
                    + (result.Errors.Count > 3 ? $" 等 {result.Errors.Count} 处有误" : string.Empty);
            }
            else
            {
                ClaimsHeaderText = result.Claims.Count > 0
                    ? $"扩展参数（{result.Claims.Count} 项）"
                    : "扩展参数（可选）";
                ClaimsValidationHint = string.Empty;
            }

            OnPropertyChanged(nameof(CanGenerateLicense));
            return result;
        }

        return UpdateClaimsStateFromRawText(Workspace.ClaimsText);
    }

    private void ApplyRecordForSigning(KeyRecord record, bool silent = false)
    {
        if (string.IsNullOrWhiteSpace(record.PrivateKey))
        {
            if (!silent)
            {
                SetStatus("该密钥无私钥，请选含私钥的记录", StatusKind.Warning);
            }
            return;
        }

        _applyingKeyRecord = true;
        try
        {
            Workspace.PrivateKey = record.PrivateKey.Trim();
            Workspace.ActiveKeyId = record.Id;
            Workspace.ActiveKeyName = record.Name;
            Workspace.PublicKey = ResolvePairedPublicKey(record);
            Workspace.ExplicitKeySelectedByUser = false;
        }
        finally
        {
            _applyingKeyRecord = false;
        }

        _ = SavePreferenceSafeAsync(PreferenceKeys.LastActiveKeyId, record.Id.ToString("D"));

        if (!silent)
        {
            SetStatus($"已切换密钥“{record.Name}”", StatusKind.Success);
        }

        OnPropertyChanged(nameof(HasKeyProfileMismatch));
        OnPropertyChanged(nameof(KeyProfileMismatchText));
    }

    private static string ResolvePairedPublicKey(KeyRecord record)
    {
        if (!string.IsNullOrWhiteSpace(record.PublicKey))
        {
            return record.PublicKey.Trim();
        }

        try
        {
            return RsaKeyValidator.DerivePublicKeyPem(record.PrivateKey);
        }
        catch
        {
            return string.Empty;
        }
    }

    private void SyncDerivedPublicKeyForPrivateKey(string privatePem)
    {
        if (string.IsNullOrWhiteSpace(privatePem))
        {
            Workspace.PublicKey = string.Empty;
            return;
        }

        var check = RsaKeyValidator.ValidatePrivateKeyPem(privatePem);
        Workspace.PublicKey = check.IsValid ? RsaKeyValidator.DerivePublicKeyPem(privatePem) : string.Empty;
    }

    // ==================== 辅助 UI 命令 ====================

    [RelayCommand]
    private void ToggleKeyAdvanced() => IsKeyAdvancedExpanded = !IsKeyAdvancedExpanded;

    [RelayCommand]
    private void ToggleClaims() => IsClaimsExpanded = !IsClaimsExpanded;

    [RelayCommand]
    private void ToggleMachineDetail() => IsMachineDetailExpanded = !IsMachineDetailExpanded;

    [RelayCommand]
    private void ToggleClaimsMode()
    {
        if (IsStructuredClaimsMode)
        {
            SyncRawClaimsTextFromStructured();
            IsStructuredClaimsMode = false;
            UpdateClaimsStateFromRawText(Workspace.ClaimsText);
        }
        else
        {
            var rawCheck = ClaimsSchemaEngine.ParseRawClaimsStrict(Workspace.ClaimsText, scopePreset: null);
            if (!rawCheck.IsValid)
            {
                SetStatus($"文本格式有误：{rawCheck.Errors[0].Message}", StatusKind.Warning);
                return;
            }

            RebuildStructuredClaimsCollections(ActiveScopePreset, rawCheck.Claims);
            IsStructuredClaimsMode = true;
            ValidateActiveClaims();
        }
    }

    [RelayCommand]
    private void AddCustomClaim()
    {
        CustomClaimEntries.Add(new CustomClaimEntryItem(string.Empty, string.Empty, OnStructuredClaimChanged));
        IsClaimsExpanded = true;
    }

    [RelayCommand]
    private void RemoveCustomClaim(CustomClaimEntryItem? item)
    {
        if (item != null && CustomClaimEntries.Remove(item))
        {
            OnStructuredClaimChanged();
        }
    }

    [RelayCommand]
    private void SwitchToProfileDefaultKey()
    {
        var expectedId = ActiveProductProfile?.DefaultKeyId;
        if (!expectedId.HasValue)
        {
            return;
        }

        var matched = SigningKeyRecords.FirstOrDefault(k => k.Id == expectedId.Value);
        if (matched == null)
        {
            SetStatus("默认密钥不存在，请在密钥管理检查", StatusKind.Warning);
            return;
        }

        _suppressKeySelectionApply = true;
        try
        {
            SelectedKeyRecord = matched;
        }
        finally
        {
            _suppressKeySelectionApply = false;
        }

        ApplyRecordForSigning(matched, silent: false);
    }

    [RelayCommand]
    private void ExitRenewalMode()
    {
        IsRenewalMode = false;
        RenewalBannerText = string.Empty;
        _renewalPlans.Clear();
        RenewalDeviceItems.Clear();
        NotifyRenewalModeVisuals();
    }

    private void NotifyRenewalModeVisuals()
    {
        OnPropertyChanged(nameof(IsBatchRenewalListMode));
        OnPropertyChanged(nameof(IsNotBatchRenewalListMode));
        OnPropertyChanged(nameof(IsManualCustomerMode));
        OnPropertyChanged(nameof(IsTextInputMode));
        OnPropertyChanged(nameof(Step1TitleText));
        OnPropertyChanged(nameof(ShowTextClearButton));
        OnPropertyChanged(nameof(ShowTextDeduplicateButton));
        OnPropertyChanged(nameof(IsScopeLockedSingle));
        OnPropertyChanged(nameof(IsScopeSelectable));
        OnPropertyChanged(nameof(IsTargetReady));
        OnPropertyChanged(nameof(HasTargetError));
        OnPropertyChanged(nameof(ChecklistMachineText));
        OnPropertyChanged(nameof(ChecklistConfigText));
        OnPropertyChanged(nameof(GenerateButtonText));
        OnPropertyChanged(nameof(CanGenerateLicense));
    }

    private void RefreshRenewalItemDateDisplays()
    {
        foreach (var item in RenewalDeviceItems)
        {
            item.RefreshDates(Workspace.IsPermanent);
        }
    }

    // ==================== 台账交接：安全续期 / 同客户签新机 ====================

    private void ApplyLedgerHandoff(LedgerIssuanceHandoff handoff)
    {
        if (handoff.SourceRecords.Count == 0)
        {
            return;
        }

        ExitTableImport();
        var primary = handoff.SourceRecords[0];

        var profileOpt = (primary.ProductProfileId.HasValue
                ? ProfileOptions.FirstOrDefault(o => o.ProfileId == primary.ProductProfileId.Value)
                : null)
            ?? (!string.IsNullOrWhiteSpace(primary.ProductCode)
                ? ProfileOptions.FirstOrDefault(o => o.Profile != null
                    && string.Equals(o.Profile.ProductCode.Trim(), primary.ProductCode.Trim(), StringComparison.OrdinalIgnoreCase))
                : null);

        var customerOpt = (primary.CustomerId.HasValue
                ? CustomerOptions.FirstOrDefault(o => o.CustomerId == primary.CustomerId.Value)
                : null)
            ?? (!string.IsNullOrWhiteSpace(primary.CustomerName)
                ? CustomerOptions.FirstOrDefault(o => o.Customer != null
                    && string.Equals(o.Customer.Name.Trim(), primary.CustomerName.Trim(), StringComparison.OrdinalIgnoreCase))
                : null);

        var keyRec = (primary.KeyId.HasValue
                ? SigningKeyRecords.FirstOrDefault(k => k.Id == primary.KeyId.Value)
                : null)
            ?? (!string.IsNullOrWhiteSpace(primary.KeyFingerprint)
                ? SigningKeyRecords.FirstOrDefault(k => string.Equals(k.PublicKeyFingerprint, primary.KeyFingerprint, StringComparison.OrdinalIgnoreCase))
                : null);

        _suppressProfileSelectionApply = true;
        _suppressCustomerSelectionApply = true;
        _suppressScopeClaimRebuild = true;
        try
        {
            SelectedProfileOption = profileOpt ?? ProfileOptions.FirstOrDefault();
            Workspace.ActiveProductProfileId = profileOpt?.ProfileId;

            SelectedCustomerOption = customerOpt ?? CustomerOptions.FirstOrDefault();
            Workspace.ActiveCustomerId = customerOpt?.CustomerId;

            Workspace.Product = primary.ProductCode;
            Workspace.Customer = primary.CustomerName;
            Workspace.Scope = string.IsNullOrWhiteSpace(primary.Scope) ? LicenseScopes.Standalone : primary.Scope;
            Workspace.LicenseType = string.IsNullOrWhiteSpace(primary.LicenseType) ? LicenseTypes.Official : primary.LicenseType;
            Workspace.WarnDays = Math.Clamp(primary.WarnDays, 0, 3650);
        }
        finally
        {
            _suppressScopeClaimRebuild = false;
            _suppressCustomerSelectionApply = false;
            _suppressProfileSelectionApply = false;
        }

        if (keyRec != null)
        {
            _suppressKeySelectionApply = true;
            try
            {
                SelectedKeyRecord = keyRec;
            }
            finally
            {
                _suppressKeySelectionApply = false;
            }

            ApplyRecordForSigning(keyRec, silent: true);
        }

        NotifyScopeAndPolicyStates();
        SyncLicenseTypeOptionsForActivePreset(enforcePolicyOnly: true);

        if (handoff.IsRenewalMode)
        {
            var check = RenewalBatchPlanner.ValidateSelection(handoff.SourceRecords);
            if (!check.IsValid)
            {
                ExitRenewalMode();
                SetStatus(check.Error ?? "无法续期所选设备", StatusKind.Warning);
                return;
            }

            _renewalPlans = RenewalBatchPlanner.BuildPlans(handoff.SourceRecords, durationMonths: 12);
            RenewalDeviceItems.Clear();
            foreach (var plan in _renewalPlans)
            {
                RenewalDeviceItems.Add(new RenewalDeviceListItem(plan));
            }

            IsRenewalMode = true;
            _suppressRenewalDateOverwrite = true;
            try
            {
                Workspace.IsPermanent = false;
                if (_renewalPlans.Count > 0)
                {
                    Workspace.StartDate = _renewalPlans[0].NewStartDate;
                    Workspace.EndDate = _renewalPlans[0].NewEndDate;
                }
            }
            finally
            {
                _suppressRenewalDateOverwrite = false;
            }

            ActiveDurationKey = "12";
            NotifyDurationStates();

            if (_renewalPlans.Count == 1)
            {
                // 单台续期：完整回填机器码与原参数，允许在表单微调
                var single = _renewalPlans[0];
                Workspace.SerialNo = string.IsNullOrWhiteSpace(single.TargetLabel)
                    ? single.MachineCode
                    : $"{single.TargetLabel},{single.MachineCode}";
                ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false, explicitClaimsOverride: single.OriginalClaims);

                RenewalBannerText = single.IsExtendedFromPriorEnd && single.PriorEndDate.HasValue
                    ? $"续期中（1 台）：从原到期日 {single.PriorEndDate.Value:yyyy-MM-dd} 顺延"
                    : "续期中（1 台）：原授权已过期，从今日起算";
            }
            else
            {
                // 多台续期：锁定进入安全续期清单，每台保留自身原客户、专属参数与独立顺延日期
                Workspace.SerialNo = string.Empty;
                var extendedCount = _renewalPlans.Count(p => p.IsExtendedFromPriorEnd);
                RenewalBannerText = extendedCount > 0
                    ? $"批量续期（{_renewalPlans.Count} 台）：各台按原到期日独立顺延，保留各自客户与参数"
                    : $"批量续期（{_renewalPlans.Count} 台）：原授权已过期，从今日起算，保留各自客户与参数";
            }

            NotifyRenewalModeVisuals();
            SetStatus($"已进入续期模式（{_renewalPlans.Count} 台）", StatusKind.Success);
        }
        else
        {
            // 同客户签新机：重置日期为今日起 1 年，仅带出方案 + 客户级默认参数，不拷旧设备单机参数
            ExitRenewalMode();
            Workspace.SerialNo = string.Empty;
            Workspace.IsPermanent = false;
            Workspace.StartDate = DateTime.Today;
            Workspace.EndDate = DateTime.Today.AddYears(1);
            ActiveDurationKey = "12";
            NotifyDurationStates();

            ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false);
            SetStatus("已带入客户配置，请填写新机器码", StatusKind.Success);
        }
    }

    [RelayCommand]
    private void StartNextOrder()
    {
        ExitRenewalMode();
        _suppressCustomerSelectionApply = true;
        try
        {
            SelectedCustomerOption = CustomerOptions.FirstOrDefault();
            Workspace.ActiveCustomerId = null;
        }
        finally
        {
            _suppressCustomerSelectionApply = false;
        }

        Workspace.Customer = string.Empty;
        Workspace.SerialNo = string.Empty;
        Workspace.LicenseCode = string.Empty;
        _lastIssuedArtifacts.Clear();
        ExitTableImport();
        VerificationReport = string.Empty;
        LicenseOutputBadge = "尚未生成";

        if (ActiveProductProfile != null)
        {
            ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false);
        }
        else
        {
            Workspace.ClaimsText = string.Empty;
            StructuredClaimFields.Clear();
            CustomClaimEntries.Clear();
            ValidateActiveClaims();
        }

        SetStatus("已重置客户与机器码，可签发下一单", StatusKind.Info);
    }

    [RelayCommand]
    private async Task QuickCreateCustomerAsync()
    {
        var name = await _files.PromptAsync(
            "新建客户档案",
            "请输入客户名称：",
            initialValue: Workspace.Customer.Trim(),
            placeholder: "例如：星辰科技");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var existing = await _customerStore.LoadAsync();
            var now = DateTimeOffset.UtcNow;
            var newCustomer = new CustomerRecord
            {
                Id = Guid.NewGuid(),
                Name = name.Trim(),
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };

            var check = DirectoryValidators.ValidateCustomer(newCustomer, existing);
            if (!check.IsValid)
            {
                SetStatus(check.Error ?? "客户名称有误", StatusKind.Warning);
                return;
            }

            await _customerStore.UpsertAsync(newCustomer);
            Workspace.NotifyDataChanged();
            Workspace.PendingSelectCustomerId = newCustomer.Id;
            await RefreshDirectoryContextAsync(forceRefreshActiveSelection: false);
            _lastSyncedDataVersion = Workspace.DataVersion;
            SetStatus($"已新建并选定客户“{newCustomer.Name}”", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("新建客户失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private Task NavigateToKeysAsync() => AppShell.NavigateToSectionAsync("keys");

    [RelayCommand]
    private Task NavigateToDirectoryAsync() => AppShell.NavigateToSectionAsync("directory");

    [RelayCommand]
    private async Task ApplyTemplateAsync(string? template)
    {
        if (template is not ("standalone" or "server" or "device"))
        {
            return;
        }

        if (IsBatchRenewalListMode)
        {
            return;
        }

        // 若选定了产品方案，严格阻止切换到方案未启用的场景
        if (ActiveProductProfile != null)
        {
            if (!ActiveProductProfile.ScopePresets.ContainsKey(template))
            {
                SetStatus("当前方案未启用该场景", StatusKind.Warning);
                return;
            }

            Workspace.Scope = template;
            SetStatus($"已切换至{ActiveScopeDisplayText}", StatusKind.Info);
            return;
        }

        var existingClaims = Workspace.ClaimsText.Trim();
        var isCustomClaims = existingClaims.Length > 0
            && !string.Equals(existingClaims, "maxDevices=0", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(existingClaims, "model=", StringComparison.OrdinalIgnoreCase);

        if (isCustomClaims)
        {
            var overwrite = await _files.ConfirmAsync(
                "切换授权场景",
                "切换场景将覆盖当前扩展参数，是否继续？",
                "继续切换",
                "取消");
            if (!overwrite)
            {
                return;
            }
        }

        switch (template)
        {
            case "standalone":
                Workspace.Scope = LicenseScopes.Standalone;
                Workspace.LicenseType = LicenseTypes.Official;
                Workspace.WarnDays = 15;
                Workspace.ClaimsText = string.Empty;
                IsClaimsExpanded = false;
                SetStatus("已切换至单机软件", StatusKind.Info);
                break;

            case "server":
                Workspace.Scope = LicenseScopes.Server;
                Workspace.LicenseType = LicenseTypes.Trial;
                Workspace.IsPermanent = false;
                Workspace.WarnDays = 15;
                Workspace.ClaimsText = "maxDevices=0";
                IsClaimsExpanded = true;
                SetStatus("已切换至 C/S 服务端", StatusKind.Info);
                break;

            case "device":
                Workspace.Scope = LicenseScopes.Device;
                Workspace.LicenseType = LicenseTypes.Trial;
                Workspace.IsPermanent = false;
                Workspace.WarnDays = 15;
                Workspace.ClaimsText = "model=";
                IsClaimsExpanded = true;
                SetStatus("已切换至 C/S 设备端", StatusKind.Info);
                break;
        }
    }

    // ==================== 机器码文本与表格导入 ====================

    [RelayCommand]
    private async Task OpenMachineCodeAsync()
    {
        var text = await _files.PickTextFileAsync("选择机器码文件");
        if (text == null)
        {
            return;
        }

        ExitRenewalMode();
        ExitTableImport();
        Workspace.SerialNo = text.Trim();
        SetStatus("已加载机器码文件", StatusKind.Success);
    }

    [RelayCommand]
    private async Task ImportTableFileAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            var picked = await _files.PickFileBytesAsync("选择 Excel (.xlsx) 或 CSV 表格", ".xlsx", ".csv");
            if (picked == null)
            {
                return;
            }

            // 导表格前自动退出续期模式，避免新导设备误记为续期
            ExitRenewalMode();

            _importedTableBytes = picked.Bytes;
            TableFileName = picked.FileName;
            LoadTabularSheet(picked.Bytes, picked.FileName, sheetName: null);
        }
        catch (Exception ex)
        {
            SetStatus("读取表格失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private void ExitTableImport()
    {
        _importedTableBytes = null;
        _importedTableData = null;
        TableFileName = string.Empty;
        TableImportSummary = string.Empty;
        TableSheetNames.Clear();
        TableMachineColumnOptions.Clear();
        TableOptionalColumnOptions.Clear();
        TableClaimMappings.Clear();
        TablePreviewRows.Clear();
        IsTableImportActive = false;
        SyncTableMappedFlagsOnStructuredFields();
        ValidateActiveClaims();
        OnPropertyChanged(nameof(HasMultipleTableSheets));
        OnPropertyChanged(nameof(HasTableClaimMappings));
        NotifyTableCountsChanged();
    }

    [RelayCommand]
    private void ToggleTableMappingExpanded() => IsTableMappingExpanded = !IsTableMappingExpanded;

    [RelayCommand]
    private void SelectAllReadyTableRows()
    {
        foreach (var row in TablePreviewRows)
        {
            if (row.IsReady) row.IsSelected = true;
        }

        NotifyTableCountsChanged();
    }

    [RelayCommand]
    private void UnselectAllTableRows()
    {
        foreach (var row in TablePreviewRows)
        {
            row.IsSelected = false;
        }

        NotifyTableCountsChanged();
    }

    [RelayCommand]
    private async Task SaveImportMappingToProfileAsync()
    {
        var profile = ActiveProductProfile;
        if (profile == null)
        {
            SetStatus("请先选定产品方案", StatusKind.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedTableMachineColumn))
        {
            SetStatus("请先选择机器码列", StatusKind.Warning);
            return;
        }

        try
        {
            var mapping = BuildCurrentImportMappingPreset();
            mapping.Name = $"{profile.ProductCode}-{Workspace.Scope} 表格映射";

            profile.ImportMappings ??= new List<ImportMappingPreset>();
            profile.ImportMappings.RemoveAll(m =>
                string.Equals(m.Scope, mapping.Scope, StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.MachineCodeColumn, mapping.MachineCodeColumn, StringComparison.OrdinalIgnoreCase));
            profile.ImportMappings.Insert(0, mapping);
            profile.UpdatedAtUtc = DateTimeOffset.UtcNow;

            await _profileStore.UpsertAsync(profile);
            Workspace.NotifyDataChanged();
            _lastSyncedDataVersion = Workspace.DataVersion;

            var msg = "列映射已保存到方案";
            SetStatus(msg, StatusKind.Success);

            var backupRes = await _backupCoordinator.AutoBackupIfEnabledAsync();
            if (backupRes is { Success: false })
            {
                SetStatus($"{msg}，但自动备份失败：{backupRes.Message}", StatusKind.Warning, autoDismiss: false);
            }
        }
        catch (Exception ex)
        {
            SetStatus("保存列映射失败：" + ex.Message, StatusKind.Error);
        }
    }

    private void LoadTabularSheet(byte[] bytes, string fileName, string? sheetName)
    {
        var data = TabularBatchImportService.ReadTable(bytes, fileName, sheetName);
        if (data.Headers.Count == 0)
        {
            SetStatus("表格未读取到有效表头", StatusKind.Warning);
            return;
        }

        _importedTableData = data;
        var suggestion = TabularBatchImportService.SuggestMapping(data.Headers, ActiveProductProfile, Workspace.Scope);

        _suppressTableMappingRebuild = true;
        try
        {
            TableSheetNames.Clear();
            foreach (var s in data.SheetNames) TableSheetNames.Add(s);
            SelectedTableSheetName = data.ActiveSheetName;
            OnPropertyChanged(nameof(HasMultipleTableSheets));

            TableMachineColumnOptions.Clear();
            TableOptionalColumnOptions.Clear();
            TableOptionalColumnOptions.Add(TabularClaimColumnMappingItem.NoneOption);
            foreach (var h in data.Headers)
            {
                TableMachineColumnOptions.Add(h);
                TableOptionalColumnOptions.Add(h);
            }

            SelectedTableMachineColumn = !string.IsNullOrEmpty(suggestion.Mapping.MachineCodeColumn)
                ? suggestion.Mapping.MachineCodeColumn
                : data.Headers.FirstOrDefault();
            SelectedTableLabelColumn = !string.IsNullOrEmpty(suggestion.Mapping.TargetLabelColumn)
                ? suggestion.Mapping.TargetLabelColumn
                : TabularClaimColumnMappingItem.NoneOption;
            IgnoreReservedTableClaimValues = suggestion.Mapping.IgnoreReservedClaimValues;

            RebuildTableClaimMappingItems(data.Headers, suggestion.Mapping.ClaimColumns);
            IsTableImportActive = true;
            IsTableMappingExpanded = !suggestion.MatchedSavedPreset;
        }
        finally
        {
            _suppressTableMappingRebuild = false;
        }

        ValidateActiveClaims();
        RebuildTablePreview();
        SetStatus($"已载入表格，共 {data.Rows.Count} 行", StatusKind.Success);
    }

    private void RefreshTableMappingsForActiveProfile()
    {
        if (_importedTableData == null)
        {
            return;
        }

        var suggestion = TabularBatchImportService.SuggestMapping(_importedTableData.Headers, ActiveProductProfile, Workspace.Scope);
        _suppressTableMappingRebuild = true;
        try
        {
            RebuildTableClaimMappingItems(_importedTableData.Headers, suggestion.Mapping.ClaimColumns);
        }
        finally
        {
            _suppressTableMappingRebuild = false;
        }

        ValidateActiveClaims();
        RebuildTablePreview();
    }

    private void RebuildTableClaimMappingItems(IReadOnlyList<string> headers, Dictionary<string, string>? suggested)
    {
        TableClaimMappings.Clear();
        var choices = new string[headers.Count + 1];
        choices[0] = TabularClaimColumnMappingItem.NoneOption;
        for (var i = 0; i < headers.Count; i++) choices[i + 1] = headers[i];

        var preset = ActiveScopePreset;
        if (preset?.Claims != null)
        {
            foreach (var field in preset.Claims)
            {
                if (string.IsNullOrWhiteSpace(field.Key)) continue;
                var key = field.Key.Trim();
                string? matchedCol = null;
                suggested?.TryGetValue(key, out matchedCol);
                TableClaimMappings.Add(new TabularClaimColumnMappingItem(
                    key,
                    field.Label,
                    choices,
                    matchedCol,
                    OnTableClaimMappingSelectionChanged));
            }
        }

        OnPropertyChanged(nameof(HasTableClaimMappings));
    }

    private void OnTableClaimMappingSelectionChanged()
    {
        ValidateActiveClaims();
        RebuildTablePreview();
    }

    private ImportMappingPreset BuildCurrentImportMappingPreset()
    {
        var claimCols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in TableClaimMappings)
        {
            if (!string.IsNullOrEmpty(item.EffectiveColumnName))
            {
                claimCols[item.ClaimKey] = item.EffectiveColumnName;
            }
        }

        return new ImportMappingPreset
        {
            Scope = Workspace.Scope,
            MachineCodeColumn = SelectedTableMachineColumn ?? string.Empty,
            TargetLabelColumn = string.IsNullOrWhiteSpace(SelectedTableLabelColumn)
                || SelectedTableLabelColumn == TabularClaimColumnMappingItem.NoneOption
                ? null
                : SelectedTableLabelColumn,
            ClaimColumns = claimCols,
            IgnoreReservedClaimValues = IgnoreReservedTableClaimValues
        };
    }

    private void RebuildTablePreview()
    {
        if (_importedTableData == null)
        {
            return;
        }

        // 先取公共表单当前有效参数（跳过已映射列的必填检查），供预览合并展示最终生效参数与逐行校验
        var baseClaims = GetCurrentBaseFormClaimsForPreview();
        var mapping = BuildCurrentImportMappingPreset();
        var preview = TabularBatchImportService.BuildPreviewRows(_importedTableData, mapping, ActiveScopePreset, baseClaims);

        TablePreviewRows.Clear();
        foreach (var row in preview)
        {
            TablePreviewRows.Add(new TabularPreviewRowItem(row, NotifyTableCountsChanged));
        }

        var ready = preview.Count(r => r.Status == TabularImportRowStatus.Ready);
        var blank = preview.Count(r => r.Status == TabularImportRowStatus.SkippedEmptyMachineCode);
        var dup = preview.Count(r => r.Status == TabularImportRowStatus.DuplicateMachineCode);
        var invalid = preview.Count(r => r.Status is TabularImportRowStatus.InvalidMachineCode or TabularImportRowStatus.InvalidClaims);

        TableImportSummary = $"共 {preview.Count} 行：就绪 {ready} 台 · 跳过 {blank + dup} · 异常 {invalid}";
        NotifyTableCountsChanged();
    }

    private Dictionary<string, string> GetCurrentBaseFormClaimsForPreview()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in CollectCurrentFormPairs())
        {
            var k = kv.Key.Trim();
            var v = kv.Value.Trim();
            if (!string.IsNullOrEmpty(k) && !string.IsNullOrEmpty(v))
            {
                map[k] = v;
            }
        }

        return map;
    }

    private void NotifyTableCountsChanged()
    {
        OnPropertyChanged(nameof(SelectedTableReadyCount));
        OnPropertyChanged(nameof(IsTargetReady));
        OnPropertyChanged(nameof(HasTargetError));
        OnPropertyChanged(nameof(ChecklistMachineText));
        OnPropertyChanged(nameof(GenerateButtonText));
        OnPropertyChanged(nameof(CanGenerateLicense));
    }

    [RelayCommand]
    private void ClearMachineCode()
    {
        Workspace.SerialNo = string.Empty;
        SetStatus("已清空机器码", StatusKind.Info);
    }

    [RelayCommand]
    private void DeduplicateMachineCodes()
    {
        if (!HasDuplicateMachineCodes)
        {
            return;
        }

        var removed = DuplicateMachineCodeCount;
        Workspace.SerialNo = MachineCodeBatchParser.DeduplicateText(Workspace.SerialNo);
        SetStatus($"已移除 {removed} 条重复机器码", StatusKind.Success);
    }

    [RelayCommand]
    private async Task OpenPrivateKeyAsync()
    {
        var text = await _files.PickTextFileAsync("选择私钥文件（临时载入）");
        if (text == null)
        {
            return;
        }

        var check = RsaKeyValidator.ValidatePrivateKeyPem(text);
        if (!check.IsValid)
        {
            SetStatus(check.Error ?? "私钥文件无效，请重新选择", StatusKind.Error);
            return;
        }

        _suppressKeySelectionApply = true;
        _applyingKeyRecord = true;
        try
        {
            Workspace.PrivateKey = text.Trim();
            Workspace.ActiveKeyId = null;
            Workspace.ActiveKeyName = "临时导入私钥";
            SelectedKeyRecord = null;
            // 始终按新私钥重新派生配对公钥，杜绝残留旧公钥导致验签失败
            Workspace.PublicKey = RsaKeyValidator.DerivePublicKeyPem(text);
        }
        finally
        {
            _suppressKeySelectionApply = false;
            _applyingKeyRecord = false;
        }

        SetStatus("已临时载入私钥（未保存）", StatusKind.Success);
    }

    // ==================== 有效期快捷档位 ====================

    [RelayCommand]
    private void SetDuration(string? monthsText)
    {
        if (!int.TryParse(monthsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var months)
            || months <= 0)
        {
            return;
        }

        if (IsRenewalMode && _renewalPlans.Count > 0)
        {
            RenewalBatchPlanner.ApplyDurationExtension(_renewalPlans, months);
            RefreshRenewalItemDateDisplays();

            _suppressRenewalDateOverwrite = true;
            try
            {
                Workspace.IsPermanent = false;
                Workspace.StartDate = _renewalPlans[0].NewStartDate;
                Workspace.EndDate = _renewalPlans[0].NewEndDate;
            }
            finally
            {
                _suppressRenewalDateOverwrite = false;
            }

            ActiveDurationKey = months.ToString(CultureInfo.InvariantCulture);
            NotifyDurationStates();
            OnPropertyChanged(nameof(ChecklistConfigText));
            SetStatus(
                _renewalPlans.Count == 1
                    ? $"有效期已顺延至 {_renewalPlans[0].NewEndDate:yyyy-MM-dd}"
                    : $"已为 {_renewalPlans.Count} 台设备按原到期日顺延",
                StatusKind.Info);
            return;
        }

        var range = ValidityDateRules.ComputeDuration(Workspace.StartDate, months);
        Workspace.IsPermanent = false;
        Workspace.StartDate = range.StartDate;
        Workspace.EndDate = range.EndDate;
        ActiveDurationKey = months.ToString(CultureInfo.InvariantCulture);
        NotifyDurationStates();
        SetStatus($"有效期：{range.StartDate:yyyy-MM-dd} ~ {range.EndDate:yyyy-MM-dd}", StatusKind.Info);
    }

    [RelayCommand]
    private void SetPermanent()
    {
        if (!IsOfficialTypeAllowed)
        {
            SetStatus("当前方案仅限试用授权，不可设永久", StatusKind.Warning);
            return;
        }

        Workspace.IsPermanent = true;
        Workspace.LicenseType = LicenseTypes.Official;
        ActiveDurationKey = "permanent";
        NotifyDurationStates();
        SetStatus("已设为永久正式授权", StatusKind.Info);
    }

    // ==================== 签发与交付 ====================

    private sealed record IssueTarget(
        string TargetLabel,
        string MachineCode,
        string MachineHash,
        Guid? CustomerId,
        string CustomerName,
        DateTime StartDate,
        DateTime EndDate,
        Dictionary<string, string> Claims,
        Guid? RenewedFromRecordId);

    [RelayCommand]
    private async Task GenerateLicenseAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Workspace.PrivateKey))
        {
            SetStatus("请先选择或导入签发私钥", StatusKind.Warning);
            return;
        }

        var privCheck = RsaKeyValidator.ValidatePrivateKeyPem(Workspace.PrivateKey);
        if (!privCheck.IsValid)
        {
            SetStatus(privCheck.Error ?? "当前签发私钥无效", StatusKind.Error);
            return;
        }

        if (HasWarnDaysError)
        {
            SetStatus("预警天数无效：" + WarnDaysError, StatusKind.Warning);
            return;
        }

        if (!ValidityDateRules.IsDateRangeValid(Workspace.StartDate, Workspace.EndDate, Workspace.IsPermanent))
        {
            SetStatus("终止日期不能早于起始日期", StatusKind.Warning);
            return;
        }

        if (Workspace.IsPermanent && !IsOfficialTypeAllowed)
        {
            SetStatus("当前方案仅限试用授权，不可设永久", StatusKind.Warning);
            return;
        }

        var targets = new List<IssueTarget>();
        var wasRenewalMode = IsRenewalMode;

        if (IsBatchRenewalListMode)
        {
            // 多台安全续期：每台设备严格保留自身原客户、原标签、原参数与独立顺延日期
            foreach (var plan in _renewalPlans)
            {
                targets.Add(new IssueTarget(
                    plan.TargetLabel,
                    plan.MachineCode,
                    plan.MachineHash,
                    plan.CustomerId,
                    plan.CustomerName,
                    plan.NewStartDate,
                    plan.NewEndDate,
                    new Dictionary<string, string>(plan.OriginalClaims, StringComparer.OrdinalIgnoreCase),
                    plan.SourceRecordId));
            }
        }
        else
        {
            var baseClaimsResult = ValidateActiveClaims();
            if (!baseClaimsResult.IsValid)
            {
                IsClaimsExpanded = true;
                SetStatus($"扩展参数有误：{baseClaimsResult.Errors[0].Message}", StatusKind.Error, autoDismiss: false);
                return;
            }

            if (IsTableImportActive)
            {
                var selectedRows = TablePreviewRows.Where(r => r.IsSelected && r.IsReady).ToList();
                if (selectedRows.Count == 0)
                {
                    SetStatus("请在表格预览中勾选就绪设备", StatusKind.Warning);
                    return;
                }

                var preset = ActiveScopePreset;
                foreach (var rowItem in selectedRows)
                {
                    var row = rowItem.Row;
                    var merged = new Dictionary<string, string>(baseClaimsResult.Claims, StringComparer.OrdinalIgnoreCase);
                    foreach (var ov in row.ClaimOverrides)
                    {
                        merged[ov.Key] = ov.Value;
                    }

                    var rowCheck = ClaimsSchemaEngine.ValidateAndBuild(preset, merged);
                    if (!rowCheck.IsValid)
                    {
                        SetStatus($"第 {row.SourceRowNumber} 行参数有误：{rowCheck.Errors[0].Message}", StatusKind.Error, autoDismiss: false);
                        return;
                    }

                    targets.Add(new IssueTarget(
                        row.TargetLabel,
                        row.MachineCode,
                        row.MachineHash,
                        Workspace.ActiveCustomerId,
                        Workspace.Customer.Trim(),
                        Workspace.StartDate,
                        Workspace.EndDate,
                        rowCheck.Claims,
                        null));
                }
            }
            else
            {
                var batch = MachineCodeBatchParser.Parse(Workspace.SerialNo);
                if (batch.TotalNonEmptyCount == 0)
                {
                    SetStatus("请先填入目标机器码", StatusKind.Warning);
                    return;
                }

                if (batch.InvalidCount > 0)
                {
                    SetStatus($"有 {batch.InvalidCount} 行机器码无效，请修正", StatusKind.Warning);
                    return;
                }

                var singleRenewalId = IsRenewalMode && _renewalPlans.Count == 1
                    ? _renewalPlans[0].SourceRecordId
                    : (Guid?)null;

                foreach (var line in batch.ValidUniqueLines)
                {
                    targets.Add(new IssueTarget(
                        line.TargetLabel,
                        line.MachineCode,
                        line.MachineHash,
                        Workspace.ActiveCustomerId,
                        Workspace.Customer.Trim(),
                        Workspace.StartDate,
                        Workspace.EndDate,
                        baseClaimsResult.Claims,
                        singleRenewalId));
                }
            }
        }

        try
        {
            IsBusy = true;
            VerificationReport = string.Empty;

            var issuedPairs = await Task.Run(() =>
            {
                var list = new List<(IssueTarget Target, DateTimeOffset StartUtc, DateTimeOffset? EndUtc, string Token)>(targets.Count);
                foreach (var target in targets)
                {
                    var (startUtc, endUtc) = ValidityDateRules.ToUtcBounds(target.StartDate, target.EndDate, Workspace.IsPermanent);
                    var request = new LicenseIssueRequest
                    {
                        MachineCode = target.MachineCode,
                        Product = Workspace.Product,
                        Scope = Workspace.Scope,
                        Type = Workspace.LicenseType,
                        IsPermanent = Workspace.IsPermanent,
                        StartTime = startUtc,
                        EndTime = endUtc,
                        WarnDays = Math.Max(0, Workspace.WarnDays),
                        Customer = target.CustomerName,
                        Claims = target.Claims,
                    };
                    var token = Signer.IssueLicense(request, Workspace.PrivateKey);
                    list.Add((target, startUtc, endUtc, token));
                }

                return list;
            });

            var output = string.Join(Environment.NewLine, issuedPairs.Select(p => p.Token));
            Workspace.LicenseCode = output;
            await _files.SaveAppDataTextAsync(LicenseFileName, output);

            var now = DateTimeOffset.UtcNow;
            var artifacts = new List<IssuedLicenseArtifact>(issuedPairs.Count);
            for (var i = 0; i < issuedPairs.Count; i++)
            {
                var (target, startUtc, endUtc, token) = issuedPairs[i];
                var payload = Signer.ParseLicense(token);
                var licId = !string.IsNullOrWhiteSpace(payload?.LicenseId) ? payload.LicenseId : Guid.NewGuid().ToString("N");
                artifacts.Add(new IssuedLicenseArtifact(
                    i + 1,
                    target.TargetLabel,
                    licId,
                    Workspace.Product.Trim(),
                    target.CustomerName,
                    Workspace.Scope,
                    Workspace.LicenseType,
                    Workspace.IsPermanent,
                    startUtc,
                    endUtc,
                    target.MachineCode,
                    target.MachineHash,
                    new Dictionary<string, string>(target.Claims, StringComparer.OrdinalIgnoreCase),
                    token));
            }

            _lastIssuedArtifacts = artifacts;

            var ledgerRecorded = false;
            string? ledgerWarning = null;
            if (!SkipLedgerRecording)
            {
                try
                {
                    var keyFp = RsaKeyValidator.ComputePublicKeyFingerprint(
                        !string.IsNullOrWhiteSpace(Workspace.PublicKey) ? Workspace.PublicKey : Workspace.PrivateKey);

                    var distinctCustomers = targets.Select(t => t.CustomerName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var batchCustomerName = distinctCustomers.Count == 1 ? distinctCustomers[0] : "多客户批量";
                    var batchCustomerId = distinctCustomers.Count == 1 ? targets[0].CustomerId : null;

                    IssuanceBatch? ledgerBatch = artifacts.Count > 1
                        ? new IssuanceBatch
                        {
                            Id = Guid.NewGuid(),
                            ProductProfileId = Workspace.ActiveProductProfileId,
                            ProductCode = Workspace.Product.Trim(),
                            CustomerId = batchCustomerId,
                            CustomerName = batchCustomerName,
                            Scope = Workspace.Scope,
                            LicenseType = Workspace.LicenseType,
                            ItemCount = artifacts.Count,
                            Note = wasRenewalMode
                                ? "台账批量续期"
                                : (IsTableImportActive ? $"表格批量签发：{TableFileName}" : string.Empty),
                            IssuedAtUtc = now,
                            CreatedAtUtc = now,
                            UpdatedAtUtc = now,
                        }
                        : null;

                    var ledgerRecords = new List<IssuanceRecord>(artifacts.Count);
                    for (var i = 0; i < artifacts.Count; i++)
                    {
                        var art = artifacts[i];
                        var target = issuedPairs[i].Target;
                        var payload = Signer.ParseLicense(art.LicenseToken);

                        ledgerRecords.Add(new IssuanceRecord
                        {
                            Id = Guid.NewGuid(),
                            BatchId = ledgerBatch?.Id,
                            LicenseId = art.LicenseId,
                            ProductProfileId = Workspace.ActiveProductProfileId,
                            ProductCode = art.ProductCode,
                            CustomerId = target.CustomerId,
                            CustomerName = art.CustomerName,
                            KeyId = Workspace.ActiveKeyId,
                            KeyName = Workspace.ActiveKeyName,
                            KeyFingerprint = keyFp,
                            Scope = art.Scope,
                            LicenseType = art.LicenseType,
                            IsPermanent = art.IsPermanent,
                            IssuedAtUtc = payload?.IssuedAtUtc ?? now,
                            StartTimeUtc = art.StartTimeUtc,
                            EndTimeUtc = art.EndTimeUtc,
                            WarnDays = Math.Max(0, Workspace.WarnDays),
                            TargetLabel = art.TargetLabel,
                            MachineCode = art.MachineCode,
                            MachineHash = art.MachineHash,
                            Claims = art.Claims,
                            LicenseToken = art.LicenseToken,
                            RenewedFromRecordId = target.RenewedFromRecordId,
                            Notes = wasRenewalMode ? "续期签发" : (IsTableImportActive ? $"来源表格：{TableFileName}" : string.Empty),
                            CreatedAtUtc = now,
                            UpdatedAtUtc = now,
                        });
                    }

                    await _ledgerStore.RecordIssuanceAsync(ledgerBatch, ledgerRecords);
                    Workspace.NotifyDataChanged();
                    _lastSyncedDataVersion = Workspace.DataVersion;
                    ledgerRecorded = true;
                }
                catch (Exception ledgerEx)
                {
                    ledgerWarning = "签发成功，但写入台账失败：" + ledgerEx.Message;
                }
            }

            if (wasRenewalMode)
            {
                ExitRenewalMode();
            }

            LicenseOutputBadge = artifacts.Count == 1
                ? "已生成 1 份授权"
                : $"已生成 {artifacts.Count} 份授权";

            if (!string.IsNullOrEmpty(ledgerWarning))
            {
                SetStatus(ledgerWarning, StatusKind.Warning, autoDismiss: false);
            }
            else
            {
                var successMsg = artifacts.Count == 1
                    ? "授权已生成，可复制或导出"
                    : $"已批量生成 {artifacts.Count} 份授权";
                SetStatus(successMsg, StatusKind.Success);

                if (ledgerRecorded)
                {
                    var backupRes = await _backupCoordinator.AutoBackupIfEnabledAsync();
                    if (backupRes is { Success: false })
                    {
                        SetStatus($"{successMsg}，但自动备份失败：{backupRes.Message}", StatusKind.Warning, autoDismiss: false);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            SetStatus("生成失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ShareLicenseAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
        {
            SetStatus("请先生成授权", StatusKind.Warning);
            return;
        }

        try
        {
            var artifacts = ResolveCurrentDeliveryArtifacts();
            var suggested = LicenseDeliveryPackager.BuildDefaultFileName(
                ResolveDeliveryCustomerLabel(artifacts),
                Workspace.Product,
                Workspace.Scope,
                artifacts.Count > 0 ? artifacts.Count : 1,
                artifacts.Count == 1 ? artifacts[0].TargetLabel : null,
                ".lic");

            var saved = await _files.SaveTextFileAsync(suggested, Workspace.LicenseCode, "授权文件 (.lic)", ".lic");
            if (saved != null)
            {
                SetStatus("已导出 .lic 文件", StatusKind.Success);
            }
        }
        catch (Exception ex)
        {
            SetStatus("导出失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task ExportPerDeviceZipAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var artifacts = ResolveCurrentDeliveryArtifacts();
        if (artifacts.Count == 0)
        {
            SetStatus("请先生成授权后再导出", StatusKind.Warning);
            return;
        }

        try
        {
            IsBusy = true;
            var zipBytes = await Task.Run(() => LicenseDeliveryPackager.BuildPerDeviceZipBytes(artifacts));
            var suggested = LicenseDeliveryPackager.BuildDefaultFileName(
                ResolveDeliveryCustomerLabel(artifacts),
                Workspace.Product,
                Workspace.Scope,
                artifacts.Count,
                artifacts.Count == 1 ? artifacts[0].TargetLabel : null,
                ".zip");

            var saved = await _files.SaveFileAsync(suggested, zipBytes, "分设备授权压缩包 (.zip)", ".zip");
            if (saved != null)
            {
                SetStatus($"已导出分设备 ZIP（{artifacts.Count} 份）", StatusKind.Success);
            }
        }
        catch (Exception ex)
        {
            SetStatus("导出 ZIP 失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExportManifestExcelAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var artifacts = ResolveCurrentDeliveryArtifacts();
        if (artifacts.Count == 0)
        {
            SetStatus("请先生成授权后再导出", StatusKind.Warning);
            return;
        }

        try
        {
            IsBusy = true;
            var excelBytes = await Task.Run(() => LicenseDeliveryPackager.BuildManifestExcelBytes(artifacts));
            var suggested = LicenseDeliveryPackager.BuildDefaultFileName(
                ResolveDeliveryCustomerLabel(artifacts),
                Workspace.Product,
                Workspace.Scope,
                artifacts.Count,
                artifacts.Count == 1 ? artifacts[0].TargetLabel : null,
                ".xlsx");

            var saved = await _files.SaveFileAsync(suggested, excelBytes, "授权对照清单 (.xlsx)", ".xlsx");
            if (saved != null)
            {
                SetStatus($"已导出对照表（{artifacts.Count} 条）", StatusKind.Success);
            }
        }
        catch (Exception ex)
        {
            SetStatus("导出对照表失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private string ResolveDeliveryCustomerLabel(IReadOnlyList<IssuedLicenseArtifact> artifacts)
    {
        var names = artifacts.Select(a => a.CustomerName.Trim())
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return names.Count == 1 ? names[0] : (names.Count > 1 ? "多客户" : Workspace.Customer);
    }

    private IReadOnlyList<IssuedLicenseArtifact> ResolveCurrentDeliveryArtifacts()
    {
        var currentText = (Workspace.LicenseCode ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(currentText))
        {
            return Array.Empty<IssuedLicenseArtifact>();
        }

        if (_lastIssuedArtifacts.Count > 0
            && string.Equals(LicenseDeliveryPackager.BuildCombinedLicText(_lastIssuedArtifacts).Trim(), currentText, StringComparison.Ordinal))
        {
            return _lastIssuedArtifacts;
        }

        var tokens = currentText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        var rebuilt = new List<IssuedLicenseArtifact>(tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            var payload = Signer.ParseLicense(tokens[i]);
            if (payload == null) continue;
            var code = LicenseVerificationService.EncodeMachineCode(payload.Machine) ?? string.Empty;
            var hash = MachineCodeBatchParser.ComputeMachineHash(payload.Machine);
            rebuilt.Add(new IssuedLicenseArtifact(
                i + 1,
                string.Empty,
                payload.LicenseId,
                payload.Product,
                payload.Customer ?? string.Empty,
                payload.Scope,
                payload.Type,
                payload.IsPermanent,
                payload.StartTimeUtc,
                payload.EndTimeUtc,
                code,
                hash,
                payload.Claims ?? new Dictionary<string, string>(),
                tokens[i]));
        }

        return rebuilt;
    }

    private void ApplyReverseParsedLicense(string rawText)
    {
        try
        {
            ExitRenewalMode();
            ExitTableImport();

            var parsed = LicenseVerificationService.ReverseParse(rawText, Workspace.PublicKey, _allKeyRecords);
            if (!parsed.Success || parsed.PrimaryPayload == null)
            {
                SetStatus(parsed.Error ?? "授权码解析失败", StatusKind.Error);
                return;
            }

            var payload = parsed.PrimaryPayload;
            VerificationReport = string.Empty;
            Workspace.LicenseCode = rawText.Trim();

            var matchedProfileOption = !string.IsNullOrWhiteSpace(payload.Product)
                ? ProfileOptions.FirstOrDefault(o => o.Profile != null
                    && string.Equals(o.Profile.ProductCode.Trim(), payload.Product.Trim(), StringComparison.OrdinalIgnoreCase))
                : null;
            var matchedCustomerOption = !string.IsNullOrWhiteSpace(payload.Customer)
                ? CustomerOptions.FirstOrDefault(o => o.Customer != null
                    && string.Equals(o.Customer.Name.Trim(), payload.Customer.Trim(), StringComparison.OrdinalIgnoreCase))
                : null;

            _suppressProfileSelectionApply = true;
            _suppressCustomerSelectionApply = true;
            _suppressScopeClaimRebuild = true;
            try
            {
                SelectedProfileOption = matchedProfileOption ?? ProfileOptions.FirstOrDefault();
                Workspace.ActiveProductProfileId = matchedProfileOption?.ProfileId;

                SelectedCustomerOption = matchedCustomerOption ?? CustomerOptions.FirstOrDefault();
                Workspace.ActiveCustomerId = matchedCustomerOption?.CustomerId;

                Workspace.Product = payload.Product;
                Workspace.Scope = payload.Scope;
                Workspace.LicenseType = payload.Type;
                Workspace.IsPermanent = payload.IsPermanent;
                Workspace.StartDate = payload.StartTimeUtc.ToLocalTime().Date;
                if (payload.EndTimeUtc.HasValue)
                {
                    Workspace.EndDate = payload.EndTimeUtc.Value.ToLocalTime().Date;
                }

                Workspace.WarnDays = payload.WarnDays;
                Workspace.Customer = payload.Customer ?? string.Empty;
            }
            finally
            {
                _suppressScopeClaimRebuild = false;
                _suppressCustomerSelectionApply = false;
                _suppressProfileSelectionApply = false;
            }

            NotifyScopeAndPolicyStates();
            ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false, explicitClaimsOverride: payload.Claims ?? new Dictionary<string, string>());

            Workspace.SerialNo = string.Join(Environment.NewLine, parsed.ReconstructedMachineCodes);

            LicenseOutputBadge = parsed.SignatureVerified
                ? $"已带入 {parsed.TokenCount} 份 · 签名有效"
                : $"已带入 {parsed.TokenCount} 份 · 未匹配公钥";

            SetStatus(
                parsed.SignatureVerified ? "已带入签发表单" : "已带入表单，未匹配到验签公钥",
                parsed.SignatureVerified ? StatusKind.Success : StatusKind.Warning);
        }
        catch (Exception ex)
        {
            SetStatus("带入授权失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private void TestLicense()
    {
        // 本单自校验：优先使用本次生成的真实目标机器码（兼容表格批量、批量续期与普通文本），杜绝错拿隐藏旧文本！
        string? targetMachineCodes = null;
        if (_lastIssuedArtifacts.Count > 0)
        {
            targetMachineCodes = string.Join(Environment.NewLine, _lastIssuedArtifacts.Select(a =>
                string.IsNullOrWhiteSpace(a.TargetLabel) ? a.MachineCode : $"{a.TargetLabel},{a.MachineCode}"));
        }
        else if (IsTableImportActive)
        {
            targetMachineCodes = string.Join(Environment.NewLine, TablePreviewRows
                .Where(r => r.IsSelected && r.IsReady)
                .Select(r => string.IsNullOrWhiteSpace(r.Row.TargetLabel) ? r.Row.MachineCode : $"{r.Row.TargetLabel},{r.Row.MachineCode}"));
        }
        else if (IsTextInputMode)
        {
            targetMachineCodes = Workspace.SerialNo;
        }

        var result = LicenseVerificationService.VerifyDetailed(
            Workspace.LicenseCode,
            Workspace.PublicKey,
            _allKeyRecords,
            expectedProduct: Workspace.Product,
            expectedScope: Workspace.Scope,
            targetMachineCodesText: targetMachineCodes);

        if (!string.IsNullOrEmpty(result.Error))
        {
            SetStatus(result.Error, StatusKind.Warning);
            return;
        }

        VerificationPassed = result.AllPassed;
        VerificationSummaryText = result.SummaryText;
        VerificationReport = result.ReportText;
        LicenseOutputBadge = result.AllPassed
            ? $"校验通过（{result.TotalCount} 份）"
            : $"校验异常（{result.PassedCount}/{result.TotalCount}）";

        SetStatus(
            result.AllPassed ? "本单校验通过" : $"校验异常（{result.PassedCount}/{result.TotalCount} 通过）",
            result.AllPassed ? StatusKind.Success : StatusKind.Error);
    }

    [RelayCommand]
    private async Task CopyVerificationReportAsync()
    {
        if (string.IsNullOrWhiteSpace(VerificationReport))
        {
            return;
        }

        await _files.CopyTextAsync(VerificationReport);
        SetStatus("已复制校验报告", StatusKind.Success);
    }

    [RelayCommand]
    private void CloseVerificationReport() => VerificationReport = string.Empty;

    [RelayCommand]
    private async Task CopyLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
        {
            SetStatus("没有可复制的授权码", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(Workspace.LicenseCode);
        SetStatus("已复制授权码", StatusKind.Success);
    }

    [RelayCommand]
    private async Task CopySerialNoAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.SerialNo))
        {
            SetStatus("没有可复制的机器码", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(Workspace.SerialNo);
        SetStatus("已复制机器码", StatusKind.Success);
    }

    // ==================== 派生状态刷新 ====================

    private void RefreshAllDerivedState()
    {
        NotifyScopeAndPolicyStates();
        SyncLicenseTypeOptionsForActivePreset();
        UpdateMachineCodeState(Workspace.SerialNo);
        ValidateActiveClaims();
        ActiveDurationKey = Workspace.IsPermanent ? "permanent" : MatchDurationPreset();
        NotifyDurationStates();
        OnPropertyChanged(nameof(HasPrivateKey));
        OnPropertyChanged(nameof(HasSerialNo));
        OnPropertyChanged(nameof(HasLicenseCode));
        OnPropertyChanged(nameof(ActivePrivateKeyStatusText));
        OnPropertyChanged(nameof(IsDateRangeValid));
        OnPropertyChanged(nameof(DateRangeErrorText));
        OnPropertyChanged(nameof(IsTargetReady));
        OnPropertyChanged(nameof(HasTargetError));
        OnPropertyChanged(nameof(ChecklistMachineText));
        OnPropertyChanged(nameof(ChecklistConfigText));
        OnPropertyChanged(nameof(GenerateButtonText));
        OnPropertyChanged(nameof(HasKeyProfileMismatch));
        OnPropertyChanged(nameof(KeyProfileMismatchText));
        OnPropertyChanged(nameof(CanGenerateLicense));
    }

    private void UpdateMachineCodeState(string serialNo)
    {
        var batch = MachineCodeBatchParser.Parse(serialNo);
        HardwareFactors.Clear();

        if (batch.TotalNonEmptyCount == 0)
        {
            ValidMachineCodeCount = 0;
            InvalidMachineCodeCount = 0;
            DuplicateMachineCodeCount = 0;
            HasSingleMachineDetail = false;
            IsMachineDetailExpanded = false;
            IsMachineCodeReady = false;
            HasMachineCodeError = false;
            InvalidLinesDetail = string.Empty;
            DuplicateWarningText = string.Empty;
            MachineCodeSummary = string.Empty;
        }
        else if (batch.TotalNonEmptyCount == 1)
        {
            var only = batch.Lines[0];
            DuplicateMachineCodeCount = 0;
            DuplicateWarningText = string.Empty;
            if (!only.IsValid || only.Detail == null)
            {
                ValidMachineCodeCount = 0;
                InvalidMachineCodeCount = 1;
                HasSingleMachineDetail = false;
                IsMachineDetailExpanded = false;
                IsMachineCodeReady = false;
                HasMachineCodeError = true;
                InvalidLinesDetail = only.Error ?? $"第 {only.LineNumber} 行机器码无效，请核对";
                MachineCodeSummary = "机器码无效，请检查是否粘贴完整";
            }
            else
            {
                ValidMachineCodeCount = 1;
                InvalidMachineCodeCount = 0;
                HasSingleMachineDetail = true;
                IsMachineCodeReady = true;
                HasMachineCodeError = false;
                InvalidLinesDetail = string.Empty;
                foreach (var comp in only.Detail.Components)
                {
                    HardwareFactors.Add(new HardwareFactorItem(comp.Code, comp.DisplayName, comp.Value ?? string.Empty));
                }

                var labelPrefix = string.IsNullOrEmpty(only.TargetLabel) ? string.Empty : $"[{only.TargetLabel}] ";
                MachineCodeSummary = $"{labelPrefix}有效 · 硬件 {only.Detail.Components.Count} 项（{only.Detail.MatchRequirementText}）";
            }
        }
        else
        {
            ValidMachineCodeCount = batch.ValidUniqueLines.Count;
            InvalidMachineCodeCount = batch.InvalidCount;
            DuplicateMachineCodeCount = batch.DuplicateCount;
            HasSingleMachineDetail = false;
            IsMachineDetailExpanded = false;
            IsMachineCodeReady = batch.ValidUniqueLines.Count > 0 && batch.InvalidCount == 0;
            HasMachineCodeError = batch.InvalidCount > 0;

            if (batch.InvalidCount == 0)
            {
                InvalidLinesDetail = string.Empty;
                MachineCodeSummary = batch.DuplicateCount > 0
                    ? $"已识别 {batch.ValidUniqueLines.Count} 台（{batch.DuplicateCount} 条重复）"
                    : $"已识别 {batch.ValidUniqueLines.Count} 台有效机器码";
            }
            else
            {
                var shown = string.Join("、", batch.InvalidLines.Take(5).Select(l => l.LineNumber));
                var more = batch.InvalidCount > 5 ? $" 等 {batch.InvalidCount} 行" : string.Empty;
                InvalidLinesDetail = $"第 {shown}{more} 行机器码无效，请核对";
                MachineCodeSummary = $"有效 {batch.ValidUniqueLines.Count} 台，无效 {batch.InvalidCount} 行";
            }

            DuplicateWarningText = batch.DuplicateCount > 0
                ? $"⚠ 有 {batch.DuplicateCount} 条重复，可点击“去重”"
                : string.Empty;
        }

        OnPropertyChanged(nameof(IsTargetReady));
        OnPropertyChanged(nameof(HasTargetError));
        OnPropertyChanged(nameof(ChecklistMachineText));
        OnPropertyChanged(nameof(GenerateButtonText));
        OnPropertyChanged(nameof(CanGenerateLicense));
    }

    private ClaimsBuildResult UpdateClaimsStateFromRawText(string? text)
    {
        var skipRequired = GetMappedTableClaimKeys();
        var result = ClaimsSchemaEngine.ParseRawClaimsStrict(text, ActiveScopePreset, rejectEmptyValues: false, skipRequired);
        HasClaimsBlockingError = !result.IsValid;
        if (!result.IsValid)
        {
            ClaimsHeaderText = $"扩展参数（{result.Errors.Count} 处有误）";
            ClaimsValidationHint = "⚠ " + string.Join("；", result.Errors.Take(3).Select(e => e.Message))
                + (result.Errors.Count > 3 ? $" 等 {result.Errors.Count} 处有误" : string.Empty);
            OnPropertyChanged(nameof(CanGenerateLicense));
            return result;
        }

        var emptyValueKeys = ExtractEmptyValueClaimKeys(text);
        ClaimsHeaderText = result.Claims.Count > 0
            ? $"扩展参数（{result.Claims.Count} 项）"
            : "扩展参数（可选）";
        ClaimsValidationHint = emptyValueKeys.Count > 0
            ? $"{string.Join("、", emptyValueKeys.Take(3))} 留空将不写入"
            : string.Empty;
        OnPropertyChanged(nameof(CanGenerateLicense));
        return result;
    }

    private static List<string> ExtractEmptyValueClaimKeys(string? text)
    {
        var keys = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return keys;
        }

        foreach (var raw in text.Split(['\r', '\n']))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq > 0 && string.IsNullOrWhiteSpace(line[(eq + 1)..]))
            {
                keys.Add(line[..eq].Trim());
            }
        }

        return keys;
    }

    private string MatchDurationPreset()
    {
        var start = Workspace.StartDate.Date;
        var end = Workspace.EndDate.Date;
        foreach (var months in new[] { 1, 2, 3, 6, 12 })
        {
            if (end == start.AddMonths(months))
            {
                return months.ToString(CultureInfo.InvariantCulture);
            }
        }

        return string.Empty;
    }

    private void NotifyDurationStates()
    {
        OnPropertyChanged(nameof(IsDuration1));
        OnPropertyChanged(nameof(IsDuration2));
        OnPropertyChanged(nameof(IsDuration3));
        OnPropertyChanged(nameof(IsDuration6));
        OnPropertyChanged(nameof(IsDuration12));
        OnPropertyChanged(nameof(IsDurationPermanent));
    }

    private async Task SavePreferenceSafeAsync(string key, string? value)
    {
        try
        {
            await _preferences.SetAsync(key, value);
        }
        catch
        {
            // 偏好写入失败不影响主流程
        }
    }
}
