using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;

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

    private readonly IFileService _files;
    private readonly IKeyStore _keyStore;
    private readonly IProductProfileStore _profileStore;
    private readonly ICustomerStore _customerStore;
    private readonly ILedgerStore _ledgerStore;
    private readonly IBackupCoordinator _backupCoordinator;
    private readonly IPreferenceStore _preferences;
    private readonly WorkspaceInitializer _workspaceInitializer;

    private bool _initialized;
    private bool _directoryRestoredOnce;
    private bool _suppressKeySelectionApply;
    private bool _suppressProfileSelectionApply;
    private bool _suppressCustomerSelectionApply;
    private bool _applyingKeyRecord;
    private bool _syncingOptionSelection;
    private bool _syncingWarnDays;
    private bool _syncingClaimsText;
    private bool _suppressScopeClaimRebuild;
    private DateTime? _renewalBaseEndDate;
    private readonly Dictionary<string, Guid> _renewalSourceRecordByMachineCode = new(StringComparer.Ordinal);
    private byte[]? _importedTableBytes;
    private TabularFileData? _importedTableData;
    private bool _suppressTableMappingRebuild;
    private List<IssuedLicenseArtifact> _lastIssuedArtifacts = new();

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

        ScopeOptions =
        [
            new(LicenseScopes.Standalone, "单机软件"),
            new(LicenseScopes.Server, "C/S 服务端"),
            new(LicenseScopes.Device, "C/S 设备端"),
        ];

        LicenseTypeOptions =
        [
            new(LicenseTypes.Official, "正式授权"),
            new(LicenseTypes.Trial, "试用授权"),
        ];

        SelectedScopeOption = ScopeOptions[0];
        SelectedLicenseTypeOption = LicenseTypeOptions[0];
        WarnDaysText = Workspace.WarnDays.ToString(CultureInfo.InvariantCulture);

        MachineCodeSummary = "尚未加载机器码（支持单条、多行或「设备标签,UGM3」批量粘贴）。";
        InvalidLinesDetail = string.Empty;
        DuplicateWarningText = string.Empty;
        ClaimsHeaderText = "扩展 Claims（可选）";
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

    public ObservableCollection<KeyRecord> KeyRecords { get; } = new();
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

    public NamedOption[] ScopeOptions { get; }

    public NamedOption[] LicenseTypeOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKeyProfileMismatch))]
    [NotifyPropertyChangedFor(nameof(KeyProfileMismatchText))]
    public partial KeyRecord? SelectedKeyRecord { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveProductProfile))]
    [NotifyPropertyChangedFor(nameof(HasActiveProductProfile))]
    [NotifyPropertyChangedFor(nameof(HasKeyProfileMismatch))]
    [NotifyPropertyChangedFor(nameof(KeyProfileMismatchText))]
    public partial ProfilePickerOption? SelectedProfileOption { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveCustomer))]
    public partial CustomerPickerOption? SelectedCustomerOption { get; set; }

    public ProductProfile? ActiveProductProfile => SelectedProfileOption?.Profile;

    public bool HasActiveProductProfile => ActiveProductProfile != null;

    public CustomerRecord? ActiveCustomer => SelectedCustomerOption?.Customer;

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

    public string KeyProfileMismatchText
    {
        get
        {
            if (!HasKeyProfileMismatch || ActiveProductProfile?.DefaultKeyId is not Guid expectedId)
            {
                return string.Empty;
            }

            var expectedKey = KeyRecords.FirstOrDefault(k => k.Id == expectedId);
            var keyDesc = expectedKey != null ? $"「{expectedKey.Name}」" : "（原绑定密钥已不存在）";
            return $"⚠ 当前签发密钥与方案「{ActiveProductProfile.Name}」绑定的默认密钥{keyDesc}不一致，请确认是否误选。";
        }
    }

    [ObservableProperty]
    public partial NamedOption SelectedScopeOption { get; set; }

    [ObservableProperty]
    public partial NamedOption SelectedLicenseTypeOption { get; set; }

    [ObservableProperty]
    public partial string WarnDaysText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnDaysError))]
    [NotifyPropertyChangedFor(nameof(CanGenerateLicense))]
    public partial string WarnDaysError { get; set; }

    public bool HasWarnDaysError => !string.IsNullOrWhiteSpace(WarnDaysError);

    [ObservableProperty]
    public partial string MachineCodeSummary { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInvalidLinesDetail))]
    public partial string InvalidLinesDetail { get; set; }

    public bool HasInvalidLinesDetail => !string.IsNullOrWhiteSpace(InvalidLinesDetail);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDuplicateMachineCodes))]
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
    public partial bool HasMachineCodeError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerateLicense))]
    public partial bool IsMachineCodeReady { get; set; }

    [ObservableProperty]
    public partial int ValidMachineCodeCount { get; set; }

    [ObservableProperty]
    public partial int InvalidMachineCodeCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyAdvancedToggleText))]
    public partial bool IsKeyAdvancedExpanded { get; set; }

    public string KeyAdvancedToggleText => IsKeyAdvancedExpanded
        ? "收起 PEM 原文与临时导入 ▲"
        : "展开高级：查看 PEM 原文 / 临时导入私钥或公钥 ▼";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClaimsToggleText))]
    public partial bool IsClaimsExpanded { get; set; }

    public string ClaimsToggleText => IsClaimsExpanded ? "收起 ▲" : "展开 ▼";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRawClaimsMode))]
    [NotifyPropertyChangedFor(nameof(ClaimsModeToggleText))]
    public partial bool IsStructuredClaimsMode { get; set; }

    public bool IsRawClaimsMode => !IsStructuredClaimsMode;

    public string ClaimsModeToggleText => IsStructuredClaimsMode ? "切换纯文本" : "切换结构化表单";

    public bool HasStructuredSchemaFields => StructuredClaimFields.Count > 0;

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

    public bool IsStandaloneTemplate => string.Equals(Workspace.Scope, LicenseScopes.Standalone, StringComparison.OrdinalIgnoreCase);
    public bool IsServerTemplate => string.Equals(Workspace.Scope, LicenseScopes.Server, StringComparison.OrdinalIgnoreCase);
    public bool IsDeviceTemplate => string.Equals(Workspace.Scope, LicenseScopes.Device, StringComparison.OrdinalIgnoreCase);

    public bool HasPrivateKey => !string.IsNullOrWhiteSpace(Workspace.PrivateKey);

    public bool HasPublicKey => !string.IsNullOrWhiteSpace(Workspace.PublicKey);

    public bool HasSerialNo => !string.IsNullOrWhiteSpace(Workspace.SerialNo);

    public bool HasLicenseCode => !string.IsNullOrWhiteSpace(Workspace.LicenseCode);

    public bool HasKeyRecords => KeyRecords.Count > 0;

    public string ActivePrivateKeyStatusText => HasPrivateKey
        ? (string.IsNullOrWhiteSpace(Workspace.ActiveKeyName) ? "私钥就绪（自定义 PEM）" : $"私钥就绪 · {Workspace.ActiveKeyName}")
        : "未加载签发私钥";

    public string ActivePublicKeyStatusText => HasPublicKey
        ? "校验公钥就绪"
        : "未配公钥（校验时将自动匹配密钥库）";

    public string ValiditySummaryText => Workspace.IsPermanent
        ? "永久正式授权（忽略终止日期）"
        : $"{Workspace.StartDate:yyyy-MM-dd} 至 {Workspace.EndDate:yyyy-MM-dd}";

    public bool IsDateRangeValid => ValidityDateRules.IsDateRangeValid(Workspace.StartDate, Workspace.EndDate, Workspace.IsPermanent);

    public string DateRangeErrorText => IsDateRangeValid ? string.Empty : "终止日期不能早于起始日期。";

    public bool CanGenerateLicense =>
        IsNotBusy
        && (IsTableImportActive ? SelectedTableReadyCount > 0 : IsMachineCodeReady)
        && HasPrivateKey
        && !HasWarnDaysError
        && IsDateRangeValid
        && !HasClaimsBlockingError;

    public string ChecklistMachineText
    {
        get
        {
            if (IsTableImportActive)
            {
                return SelectedTableReadyCount > 0
                    ? $"表格批量就绪 · 已勾选 {SelectedTableReadyCount} 台设备"
                    : "表格导入未勾选任何就绪设备";
            }

            return ValidMachineCodeCount == 0
                ? (InvalidMachineCodeCount > 0 ? $"机器码无效（{InvalidMachineCodeCount} 行错误）" : "待填入目标机器码（UGM3）")
                : (InvalidMachineCodeCount > 0
                    ? $"有效 {ValidMachineCodeCount} 台，{InvalidMachineCodeCount} 行格式无效"
                    : (ValidMachineCodeCount == 1
                        ? (DuplicateMachineCodeCount > 0 ? $"已就绪 · 1 台唯一机器码（含 {DuplicateMachineCodeCount} 条重复将自动去重）" : "已就绪 · 1 台有效机器码")
                        : (DuplicateMachineCodeCount > 0 ? $"已就绪 · 批量 {ValidMachineCodeCount} 台唯一（另含 {DuplicateMachineCodeCount} 条重复）" : $"已就绪 · 批量 {ValidMachineCodeCount} 台")));
        }
    }

    public string ChecklistConfigText =>
        $"{SelectedScopeOption.Label} · {SelectedLicenseTypeOption.Label} · {(Workspace.IsPermanent ? "永久有效" : $"{Workspace.StartDate:yyyy-MM-dd} ~ {Workspace.EndDate:yyyy-MM-dd}")}";

    public string GenerateButtonText
    {
        get
        {
            var count = IsTableImportActive ? SelectedTableReadyCount : ValidMachineCodeCount;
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
    [NotifyPropertyChangedFor(nameof(IsRenewalMode))]
    public partial string RenewalBannerText { get; set; }

    public bool IsRenewalMode => !string.IsNullOrWhiteSpace(RenewalBannerText);

    [ObservableProperty]
    public partial bool SkipLedgerRecording { get; set; }

    // ----- M4 表格批量导入与列映射状态 -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTextInputMode))]
    [NotifyPropertyChangedFor(nameof(ChecklistMachineText))]
    [NotifyPropertyChangedFor(nameof(GenerateButtonText))]
    [NotifyPropertyChangedFor(nameof(CanGenerateLicense))]
    public partial bool IsTableImportActive { get; set; }

    public bool IsTextInputMode => !IsTableImportActive;

    [ObservableProperty]
    public partial string TableFileName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TableImportSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? SelectedTableSheetName { get; set; }

    public bool HasMultipleTableSheets => TableSheetNames.Count > 1;

    [ObservableProperty]
    public partial string? SelectedTableMachineColumn { get; set; }

    [ObservableProperty]
    public partial string? SelectedTableLabelColumn { get; set; }

    [ObservableProperty]
    public partial bool IgnoreReservedTableClaimValues { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TableMappingToggleText))]
    public partial bool IsTableMappingExpanded { get; set; } = true;

    public string TableMappingToggleText => IsTableMappingExpanded ? "收起列映射 ▲" : "展开列映射 ▼";

    public bool HasTableClaimMappings => TableClaimMappings.Count > 0;

    public int SelectedTableReadyCount => IsTableImportActive
        ? TablePreviewRows.Count(r => r.IsSelected && r.IsReady)
        : 0;

    partial void OnSelectedTableSheetNameChanged(string? value)
    {
        if (_suppressTableMappingRebuild || !IsTableImportActive || _importedTableBytes == null || string.IsNullOrWhiteSpace(value))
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

    partial void OnSelectedScopeOptionChanged(NamedOption value)
    {
        if (_syncingOptionSelection || value == null)
        {
            return;
        }

        if (!string.Equals(Workspace.Scope, value.Value, StringComparison.OrdinalIgnoreCase))
        {
            Workspace.Scope = value.Value;
        }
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

        // 试用授权不可与永久正式授权并存，自动取消永久状态避免矛盾组合。
        if (string.Equals(value.Value, LicenseTypes.Trial, StringComparison.OrdinalIgnoreCase) && Workspace.IsPermanent)
        {
            Workspace.IsPermanent = false;
            SetStatus("试用授权不能设为永久，已自动恢复为期限模式。", StatusKind.Info);
        }
    }

    partial void OnWarnDaysTextChanged(string value)
    {
        if (_syncingWarnDays)
        {
            return;
        }

        var trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            Workspace.WarnDays = 0;
            WarnDaysError = string.Empty;
            return;
        }

        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) && days >= 0 && days <= 3650)
        {
            Workspace.WarnDays = days;
            WarnDaysError = string.Empty;
        }
        else
        {
            WarnDaysError = "请输入 0–3650 之间的整数天数。";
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
                break;

            case nameof(LicenseWorkspace.PrivateKey):
                if (!_applyingKeyRecord && Workspace.ActiveKeyId.HasValue)
                {
                    var currentActive = KeyRecords.FirstOrDefault(r => r.Id == Workspace.ActiveKeyId.Value);
                    if (currentActive == null
                        || !string.Equals(currentActive.PrivateKey.Trim(), Workspace.PrivateKey.Trim(), StringComparison.Ordinal))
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

                OnPropertyChanged(nameof(HasPrivateKey));
                OnPropertyChanged(nameof(ActivePrivateKeyStatusText));
                OnPropertyChanged(nameof(HasKeyProfileMismatch));
                OnPropertyChanged(nameof(KeyProfileMismatchText));
                OnPropertyChanged(nameof(CanGenerateLicense));
                break;

            case nameof(LicenseWorkspace.PublicKey):
            case nameof(LicenseWorkspace.ActiveKeyName):
            case nameof(LicenseWorkspace.ActiveKeyId):
                OnPropertyChanged(nameof(HasPrivateKey));
                OnPropertyChanged(nameof(HasPublicKey));
                OnPropertyChanged(nameof(ActivePrivateKeyStatusText));
                OnPropertyChanged(nameof(ActivePublicKeyStatusText));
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
                SyncOptionPickersFromWorkspace();
                NotifyTemplateStates();
                OnPropertyChanged(nameof(ChecklistConfigText));
                if (!_suppressScopeClaimRebuild)
                {
                    ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: ActiveProductProfile != null);
                }
                break;

            case nameof(LicenseWorkspace.LicenseType):
                SyncOptionPickersFromWorkspace();
                OnPropertyChanged(nameof(ChecklistConfigText));
                break;

            case nameof(LicenseWorkspace.IsPermanent):
                if (Workspace.IsPermanent && !string.Equals(Workspace.LicenseType, LicenseTypes.Official, StringComparison.OrdinalIgnoreCase))
                {
                    Workspace.LicenseType = LicenseTypes.Official;
                }

                ActiveDurationKey = Workspace.IsPermanent ? "permanent" : MatchDurationPreset();
                NotifyDurationStates();
                OnPropertyChanged(nameof(ValiditySummaryText));
                OnPropertyChanged(nameof(IsDateRangeValid));
                OnPropertyChanged(nameof(DateRangeErrorText));
                OnPropertyChanged(nameof(ChecklistConfigText));
                OnPropertyChanged(nameof(CanGenerateLicense));
                break;

            case nameof(LicenseWorkspace.StartDate):
            case nameof(LicenseWorkspace.EndDate):
                if (!Workspace.IsPermanent)
                {
                    ActiveDurationKey = MatchDurationPreset();
                    NotifyDurationStates();
                }

                OnPropertyChanged(nameof(ValiditySummaryText));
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
                }
                break;
        }
    }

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
                var detail = summary.MigratedStandalonePem
                    ? $"已自动将 {summary.MigratedKeyRecords} 条历史密钥与独立 PEM 加密迁移至本地安全存储。"
                    : $"已自动将 {summary.MigratedKeyRecords} 条历史密钥加密迁移至本地安全存储。";
                SetStatus(detail, StatusKind.Info);
            }

            // 恢复上次选中的签发密钥与产品方案偏好（重启不再清零）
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

    public async Task RefreshKeyRecordsAsync()
    {
        try
        {
            var preferredId = Workspace.ActiveKeyId;
            var records = await _keyStore.LoadAsync();

            _suppressKeySelectionApply = true;
            try
            {
                KeyRecords.Clear();
                foreach (var record in records)
                {
                    KeyRecords.Add(record);
                }

                OnPropertyChanged(nameof(HasKeyRecords));

                KeyRecord? matched = null;
                if (preferredId.HasValue)
                {
                    matched = KeyRecords.FirstOrDefault(r => r.Id == preferredId.Value);
                }

                if (matched == null && !string.IsNullOrWhiteSpace(Workspace.PrivateKey))
                {
                    matched = KeyRecords.FirstOrDefault(r =>
                        !string.IsNullOrWhiteSpace(r.PrivateKey)
                        && string.Equals(r.PrivateKey.Trim(), Workspace.PrivateKey.Trim(), StringComparison.Ordinal));
                }

                if (matched != null)
                {
                    SelectedKeyRecord = matched;
                    _applyingKeyRecord = true;
                    try
                    {
                        Workspace.ActiveKeyId = matched.Id;
                        Workspace.ActiveKeyName = matched.Name;
                        if (string.IsNullOrWhiteSpace(Workspace.PrivateKey) && !string.IsNullOrWhiteSpace(matched.PrivateKey))
                        {
                            Workspace.PrivateKey = matched.PrivateKey.Trim();
                            Workspace.PublicKey = matched.PublicKey.Trim();
                        }
                    }
                    finally
                    {
                        _applyingKeyRecord = false;
                    }
                }
                else if (KeyRecords.Count > 0 && string.IsNullOrWhiteSpace(Workspace.PrivateKey))
                {
                    var firstWithPrivate = KeyRecords.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.PrivateKey))
                        ?? KeyRecords[0];
                    SelectedKeyRecord = firstWithPrivate;
                    _suppressKeySelectionApply = false;
                    ApplyRecordForSigning(firstWithPrivate, silent: true);
                }
                else
                {
                    if (preferredId.HasValue && matched == null)
                    {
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
                    }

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
            SetStatus("加载密钥记录失败：" + ex.Message, StatusKind.Error);
        }
    }

    public async Task RefreshDirectoryContextAsync()
    {
        try
        {
            var profiles = await _profileStore.LoadAsync();
            var customers = await _customerStore.LoadAsync();

            var pendingProfileId = Workspace.PendingSelectProductProfileId;
            var pendingCustomerId = Workspace.PendingSelectCustomerId;
            Workspace.PendingSelectProductProfileId = null;
            Workspace.PendingSelectCustomerId = null;

            var targetProfileId = pendingProfileId ?? Workspace.ActiveProductProfileId;
            var targetCustomerId = pendingCustomerId ?? Workspace.ActiveCustomerId;

            _suppressProfileSelectionApply = true;
            _suppressCustomerSelectionApply = true;
            try
            {
                ProfileOptions.Clear();
                ProfileOptions.Add(new ProfilePickerOption(null, "（不使用方案 · 自由模式）", null));
                foreach (var p in profiles)
                {
                    ProfileOptions.Add(new ProfilePickerOption(p.Id, $"{p.Name} ({p.ProductCode})", p));
                }

                CustomerOptions.Clear();
                CustomerOptions.Add(new CustomerPickerOption(null, "（不指定客户 · 手动输入）", null));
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

            // 首次启动恢复上次产品方案，或响应从“客户与方案”页跳转来的“去签发”动作
            if (pendingProfileId.HasValue && SelectedProfileOption?.Profile != null)
            {
                ApplyProductProfile(SelectedProfileOption.Profile, silent: false);
            }
            else if (!_directoryRestoredOnce && SelectedProfileOption?.Profile != null)
            {
                _directoryRestoredOnce = true;
                ApplyProductProfile(SelectedProfileOption.Profile, silent: true);
            }
            else
            {
                _directoryRestoredOnce = true;
            }

            if (pendingCustomerId.HasValue && SelectedCustomerOption?.Customer != null)
            {
                ApplyCustomer(SelectedCustomerOption.Customer, silent: false);
            }

            if (Workspace.PendingLedgerHandoff is { } handoff)
            {
                Workspace.PendingLedgerHandoff = null;
                ApplyLedgerHandoff(handoff);
            }

            OnPropertyChanged(nameof(HasKeyProfileMismatch));
            OnPropertyChanged(nameof(KeyProfileMismatchText));
        }
        catch (Exception ex)
        {
            SetStatus("加载产品方案与客户档案失败：" + ex.Message, StatusKind.Error);
        }
    }

    private void ApplyProductProfile(ProductProfile? profile, bool silent)
    {
        Workspace.ActiveProductProfileId = profile?.Id;
        _ = SavePreferenceSafeAsync(PreferenceKeys.LastProductProfileId, profile?.Id.ToString("D"));

        if (profile == null)
        {
            StructuredClaimFields.Clear();
            OnPropertyChanged(nameof(HasStructuredSchemaFields));
            IsStructuredClaimsMode = false;
            UpdateClaimsStateFromRawText(Workspace.ClaimsText);
            OnPropertyChanged(nameof(HasKeyProfileMismatch));
            OnPropertyChanged(nameof(KeyProfileMismatchText));
            if (!silent)
            {
                SetStatus("已切换为自由签发模式（不绑定产品方案）。", StatusKind.Info);
            }
            return;
        }

        Workspace.Product = profile.ProductCode.Trim();

        // 若当前方案只配置了特定 Scope，且当前 Scope 不在其中，自动切到方案已配的首个 Scope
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

        // 若方案绑定了默认密钥且存在于本机密钥库，自动切换以防跨产品用错私钥
        if (profile.DefaultKeyId.HasValue)
        {
            var boundKey = KeyRecords.FirstOrDefault(k => k.Id == profile.DefaultKeyId.Value);
            if (boundKey != null && !string.IsNullOrWhiteSpace(boundKey.PrivateKey))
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

        ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: true);
        OnPropertyChanged(nameof(HasKeyProfileMismatch));
        OnPropertyChanged(nameof(KeyProfileMismatchText));

        if (!silent)
        {
            SetStatus($"已应用产品方案「{profile.Name}」（Product={profile.ProductCode}）。", StatusKind.Success);
        }
    }

    private void ApplyCustomer(CustomerRecord? customer, bool silent)
    {
        Workspace.ActiveCustomerId = customer?.Id;
        if (customer == null)
        {
            if (!silent)
            {
                SetStatus("已取消客户档案绑定，可手动填写客户名称。", StatusKind.Info);
            }
            return;
        }

        Workspace.Customer = customer.Name;
        ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false);

        if (!silent)
        {
            var matchedCount = ActiveScopePreset?.Claims?.Count(f => customer.DefaultClaims.ContainsKey(f.Key))
                ?? customer.DefaultClaims.Count;
            var hint = matchedCount > 0
                ? $"已选定客户「{customer.Name}」，并按当前作用域自动回填 {matchedCount} 项默认 Claims。"
                : $"已选定客户「{customer.Name}」。";
            SetStatus(hint, StatusKind.Success);
        }
    }

    private void ApplyActiveScopePresetAndRebuildClaims(bool applyScopeDefaults, IDictionary<string, string>? explicitClaimsOverride = null)
    {
        var preset = ActiveScopePreset;
        if (applyScopeDefaults && preset != null)
        {
            Workspace.LicenseType = string.IsNullOrWhiteSpace(preset.DefaultLicenseType)
                ? LicenseTypes.Official
                : preset.DefaultLicenseType;
            Workspace.WarnDays = Math.Clamp(preset.DefaultWarnDays, 0, 3650);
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
        ValidateActiveClaims();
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

        OnPropertyChanged(nameof(HasStructuredSchemaFields));
    }

    private void OnStructuredClaimChanged()
    {
        SyncRawClaimsTextFromStructured();
        ValidateActiveClaims();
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

    private ClaimsBuildResult ValidateActiveClaims()
    {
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

            var result = ClaimsSchemaEngine.ValidateAndBuild(ActiveScopePreset, pairs);

            // 将校验错误精准回填到每个结构化字段行下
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
                ClaimsHeaderText = $"扩展 Claims（存在 {result.Errors.Count} 处校验错误）";
                ClaimsValidationHint = "⚠ " + string.Join("；", result.Errors.Take(3).Select(e => e.Message))
                    + (result.Errors.Count > 3 ? $" 等 {result.Errors.Count} 处错误（修正后方可签发）" : "（修正后方可签发）");
            }
            else
            {
                ClaimsHeaderText = result.Claims.Count > 0
                    ? $"扩展 Claims（{result.Claims.Count} 项生效）"
                    : "扩展 Claims（可选）";
                ClaimsValidationHint = string.Empty;
            }

            OnPropertyChanged(nameof(CanGenerateLicense));
            return result;
        }

        return UpdateClaimsStateFromRawText(Workspace.ClaimsText);
    }

    private void ApplyRecordForSigning(KeyRecord record, bool silent = false)
    {
        var hasPriv = !string.IsNullOrWhiteSpace(record.PrivateKey);
        var hasPub = !string.IsNullOrWhiteSpace(record.PublicKey);

        if (!hasPriv && !hasPub)
        {
            SetStatus($"密钥记录“{record.Name}”为空，请先在密钥管理页补全。", StatusKind.Warning);
            return;
        }

        if (hasPriv)
        {
            _applyingKeyRecord = true;
            try
            {
                Workspace.PrivateKey = record.PrivateKey.Trim();
                Workspace.ActiveKeyId = record.Id;
                Workspace.ActiveKeyName = record.Name;
                Workspace.PublicKey = hasPub ? record.PublicKey.Trim() : string.Empty;
            }
            finally
            {
                _applyingKeyRecord = false;
            }

            _ = SavePreferenceSafeAsync(PreferenceKeys.LastActiveKeyId, record.Id.ToString("D"));

            if (!silent)
            {
                var msg = hasPub
                    ? $"已切换签发密钥为“{record.Name}”（私钥 + 公钥均已就绪）。"
                    : $"已切换签发私钥为“{record.Name}”（该记录未配置公钥，不影响签发）。";
                SetStatus(msg, StatusKind.Success);
            }
        }
        else
        {
            Workspace.PublicKey = record.PublicKey.Trim();
            if (!silent)
            {
                SetStatus($"“{record.Name}”仅含公钥，已载入用于校验；签发授权请选用含私钥的记录。", StatusKind.Warning);
            }
        }

        OnPropertyChanged(nameof(HasKeyProfileMismatch));
        OnPropertyChanged(nameof(KeyProfileMismatchText));
    }

    private async Task SavePreferenceSafeAsync(string key, string? value)
    {
        try
        {
            await _preferences.SetAsync(key, value);
        }
        catch
        {
            // 偏好写入失败不影响当前签发操作。
        }
    }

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
            var parsed = ClaimsSchemaEngine.ParseRawClaimsStrict(Workspace.ClaimsText);
            if (!parsed.IsValid)
            {
                SetStatus("纯文本 Claims 存在语法错误，请修正后再切换回结构化表单：" + parsed.Errors[0].Message, StatusKind.Warning);
                return;
            }

            RebuildStructuredClaimsCollections(ActiveScopePreset, parsed.Claims);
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

        var match = KeyRecords.FirstOrDefault(k => k.Id == expectedId.Value);
        if (match == null || string.IsNullOrWhiteSpace(match.PrivateKey))
        {
            SetStatus("方案绑定的默认密钥不存在或缺少私钥，请前往“密钥管理”或“客户与方案”重新绑定。", StatusKind.Warning);
            return;
        }

        _suppressKeySelectionApply = true;
        try
        {
            SelectedKeyRecord = match;
        }
        finally
        {
            _suppressKeySelectionApply = false;
        }

        ApplyRecordForSigning(match, silent: false);
    }

    [RelayCommand]
    private void ExitRenewalMode()
    {
        _renewalBaseEndDate = null;
        _renewalSourceRecordByMachineCode.Clear();
        RenewalBannerText = string.Empty;
    }

    private void ApplyLedgerHandoff(LedgerIssuanceHandoff handoff)
    {
        if (handoff.SourceRecords.Count == 0)
        {
            return;
        }

        var primary = handoff.SourceRecords[0];

        // 匹配产品方案、客户与签发密钥
        var matchedProfile = (primary.ProductProfileId.HasValue
                ? ProfileOptions.FirstOrDefault(o => o.ProfileId == primary.ProductProfileId.Value)
                : null)
            ?? (!string.IsNullOrWhiteSpace(primary.ProductCode)
                ? ProfileOptions.FirstOrDefault(o => o.Profile != null
                    && string.Equals(o.Profile.ProductCode.Trim(), primary.ProductCode.Trim(), StringComparison.OrdinalIgnoreCase))
                : null);

        var matchedCustomer = (primary.CustomerId.HasValue
                ? CustomerOptions.FirstOrDefault(o => o.CustomerId == primary.CustomerId.Value)
                : null)
            ?? (!string.IsNullOrWhiteSpace(primary.CustomerName)
                ? CustomerOptions.FirstOrDefault(o => o.Customer != null
                    && string.Equals(o.Customer.Name.Trim(), primary.CustomerName.Trim(), StringComparison.OrdinalIgnoreCase))
                : null);

        var matchedKey = (primary.KeyId.HasValue
                ? KeyRecords.FirstOrDefault(k => k.Id == primary.KeyId.Value && !string.IsNullOrWhiteSpace(k.PrivateKey))
                : null)
            ?? (!string.IsNullOrWhiteSpace(primary.KeyFingerprint)
                ? KeyRecords.FirstOrDefault(k => string.Equals(k.PublicKeyFingerprint, primary.KeyFingerprint, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(k.PrivateKey))
                : null);

        if (matchedKey != null)
        {
            _suppressKeySelectionApply = true;
            try
            {
                SelectedKeyRecord = matchedKey;
            }
            finally
            {
                _suppressKeySelectionApply = false;
            }

            ApplyRecordForSigning(matchedKey, silent: true);
        }

        _suppressProfileSelectionApply = true;
        _suppressCustomerSelectionApply = true;
        _suppressScopeClaimRebuild = true;
        try
        {
            SelectedProfileOption = matchedProfile ?? ProfileOptions.FirstOrDefault();
            Workspace.ActiveProductProfileId = matchedProfile?.ProfileId;

            SelectedCustomerOption = matchedCustomer ?? CustomerOptions.FirstOrDefault();
            Workspace.ActiveCustomerId = matchedCustomer?.CustomerId;

            Workspace.Product = primary.ProductCode;
            Workspace.Scope = string.IsNullOrWhiteSpace(primary.Scope) ? LicenseScopes.Standalone : primary.Scope;
            Workspace.LicenseType = string.IsNullOrWhiteSpace(primary.LicenseType) ? LicenseTypes.Official : primary.LicenseType;
            Workspace.WarnDays = Math.Clamp(primary.WarnDays, 0, 3650);
            Workspace.Customer = primary.CustomerName;
            Workspace.LicenseCode = string.Empty;
            VerificationReport = string.Empty;
            LicenseOutputBadge = "尚未生成";
        }
        finally
        {
            _suppressScopeClaimRebuild = false;
            _suppressCustomerSelectionApply = false;
            _suppressProfileSelectionApply = false;
        }

        ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false, explicitClaimsOverride: primary.Claims);

        if (IsTableImportActive)
        {
            ExitTableImport();
        }

        if (handoff.IsRenewalMode)
        {
            _renewalSourceRecordByMachineCode.Clear();
            var lines = new List<string>(handoff.SourceRecords.Count);
            foreach (var rec in handoff.SourceRecords)
            {
                if (string.IsNullOrWhiteSpace(rec.MachineCode))
                {
                    continue;
                }

                _renewalSourceRecordByMachineCode[rec.MachineCode.Trim()] = rec.Id;
                lines.Add(string.IsNullOrWhiteSpace(rec.TargetLabel)
                    ? rec.MachineCode.Trim()
                    : $"{rec.TargetLabel.Trim()},{rec.MachineCode.Trim()}");
            }

            Workspace.SerialNo = string.Join(Environment.NewLine, lines);

            var today = DateTime.Today;
            var endDates = handoff.SourceRecords
                .Where(r => !r.IsPermanent && r.EndTimeUtc.HasValue)
                .Select(r => r.EndTimeUtc!.Value.ToLocalTime().Date)
                .ToList();

            var unexpiredMin = endDates.Where(d => d >= today).OrderBy(d => d).Cast<DateTime?>().FirstOrDefault();
            var baseEndDate = unexpiredMin ?? endDates.OrderByDescending(d => d).Cast<DateTime?>().FirstOrDefault();
            _renewalBaseEndDate = baseEndDate;

            var startSeed = primary.StartTimeUtc == default ? today : primary.StartTimeUtc.ToLocalTime().Date;
            var range = ValidityDateRules.ComputeDuration(startSeed, months: 12, today: today, renewalBaseEndDate: baseEndDate);
            Workspace.IsPermanent = false;
            Workspace.StartDate = range.StartDate;
            Workspace.EndDate = range.EndDate;
            ActiveDurationKey = "12";
            NotifyDurationStates();

            var countDesc = handoff.SourceRecords.Count == 1 ? "1 台设备" : $"{handoff.SourceRecords.Count} 台设备";
            RenewalBannerText = range.IsExtendedFromPriorEnd && baseEndDate.HasValue
                ? $"续期模式（{countDesc}）：已基于原到期日 {baseEndDate.Value:yyyy-MM-dd} 自动顺延，起始日保持立即生效；点击快捷档位将按原到期日顺延。"
                : (baseEndDate.HasValue
                    ? $"续期模式（{countDesc}）：原授权已过期（{baseEndDate.Value:yyyy-MM-dd}），已从今日重新起算。"
                    : $"续期模式（{countDesc}）：已带入原设备机器码与配置，请确认有效期后签发。");

            SetStatus($"已进入续期模式（{countDesc}），有效期已预置至 {range.EndDate:yyyy-MM-dd}。", StatusKind.Success);
        }
        else
        {
            ExitRenewalMode();
            Workspace.SerialNo = string.Empty;
            SetStatus($"已复用「{(string.IsNullOrWhiteSpace(primary.CustomerName) ? primary.ProductCode : primary.CustomerName)}」的方案与 Claims，请填入新设备机器码。", StatusKind.Success);
        }
    }

    [RelayCommand]
    private void StartNextOrder()
    {
        ExitRenewalMode();
        // 防串单：保留当前产品方案、签发密钥、Scope 与有效期，清空客户、机器码、结果与手工 Claims 覆写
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
            OnPropertyChanged(nameof(HasStructuredSchemaFields));
            ValidateActiveClaims();
        }

        SetStatus("已开始下一单：已保留当前产品方案与密钥，清空上一客户的机器码与信息以防串单。", StatusKind.Info);
    }

    [RelayCommand]
    private async Task QuickCreateCustomerAsync()
    {
        var name = await _files.PromptAsync(
            "快速新建客户档案",
            "请输入客户 / 经销商名称（后续可在“客户与方案”补充默认 Claims）：",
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
                SetStatus(check.Error ?? "客户名称校验未通过。", StatusKind.Warning);
                return;
            }

            await _customerStore.UpsertAsync(newCustomer);
            Workspace.PendingSelectCustomerId = newCustomer.Id;
            await RefreshDirectoryContextAsync();
            SetStatus($"已新建并选定客户档案“{newCustomer.Name}”。", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("新建客户失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private Task NavigateToKeysAsync()
        => AppShell.NavigateToSectionAsync("keys");

    [RelayCommand]
    private Task NavigateToDirectoryAsync()
        => AppShell.NavigateToSectionAsync("directory");

    [RelayCommand]
    private async Task ApplyTemplateAsync(string? template)
    {
        // 若已启用产品方案，切换 Scope 直接按方案预设刷新即可，无需覆盖成硬编码旧模板
        if (ActiveProductProfile != null && template is "standalone" or "server" or "device")
        {
            Workspace.Scope = template;
            SetStatus($"已按方案「{ActiveProductProfile.Name}」切换至 {SelectedScopeOption.Label}。", StatusKind.Info);
            return;
        }

        var existingClaims = Workspace.ClaimsText.Trim();
        var isCustomClaims = existingClaims.Length > 0
            && !string.Equals(existingClaims, "maxDevices=0", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(existingClaims, "model=", StringComparison.OrdinalIgnoreCase);

        if (isCustomClaims)
        {
            var overwrite = await _files.ConfirmAsync(
                "切换场景模板",
                "当前已自定义扩展 Claims，切换模板将替换 Claims 内容。是否继续？",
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
                SetStatus("已应用「单机软件」模板。", StatusKind.Info);
                break;

            case "server":
                Workspace.Scope = LicenseScopes.Server;
                Workspace.LicenseType = LicenseTypes.Trial;
                Workspace.IsPermanent = false;
                Workspace.WarnDays = 15;
                Workspace.ClaimsText = "maxDevices=0";
                IsClaimsExpanded = true;
                SetStatus("已应用「C/S 服务端」模板（maxDevices=0 表示不限设备数）。", StatusKind.Info);
                break;

            case "device":
                Workspace.Scope = LicenseScopes.Device;
                Workspace.LicenseType = LicenseTypes.Trial;
                Workspace.IsPermanent = false;
                Workspace.WarnDays = 15;
                Workspace.ClaimsText = "model=";
                IsClaimsExpanded = true;
                SetStatus("已应用「C/S 设备端」模板，请补充设备型号或按需删除空项。", StatusKind.Info);
                break;
        }
    }

    [RelayCommand]
    private void ApplyPrivateKey()
        => ApplyKeyPart(includePrivate: true, includePublic: false);

    [RelayCommand]
    private void ApplyPublicKey()
        => ApplyKeyPart(includePrivate: false, includePublic: true);

    private void ApplyKeyPart(bool includePrivate, bool includePublic)
    {
        var record = SelectedKeyRecord;
        if (record == null)
        {
            SetStatus("请先在“密钥管理”页添加并选择密钥记录。", StatusKind.Warning);
            return;
        }

        if (includePrivate)
        {
            if (string.IsNullOrWhiteSpace(record.PrivateKey))
            {
                SetStatus($"所选记录“{record.Name}”没有私钥。", StatusKind.Warning);
                return;
            }

            _applyingKeyRecord = true;
            try
            {
                Workspace.PrivateKey = record.PrivateKey.Trim();
                Workspace.ActiveKeyId = record.Id;
                Workspace.ActiveKeyName = record.Name;
            }
            finally
            {
                _applyingKeyRecord = false;
            }

            _ = SavePreferenceSafeAsync(PreferenceKeys.LastActiveKeyId, record.Id.ToString("D"));
            SetStatus($"已仅应用“{record.Name}”的私钥。", StatusKind.Success);
            return;
        }

        if (includePublic)
        {
            if (string.IsNullOrWhiteSpace(record.PublicKey))
            {
                SetStatus($"所选记录“{record.Name}”没有公钥。", StatusKind.Warning);
                return;
            }

            Workspace.PublicKey = record.PublicKey.Trim();
            SetStatus($"已仅应用“{record.Name}”的公钥（用于校验授权）。", StatusKind.Success);
        }
    }

    [RelayCommand]
    private async Task OpenMachineCodeAsync()
    {
        var text = await _files.PickTextFileAsync("选择机器码文件");
        if (text == null)
        {
            return;
        }

        ExitTableImport();
        Workspace.SerialNo = text.Trim();
        SetStatus("机器码文件已加载。", StatusKind.Success);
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
            var picked = await _files.PickFileBytesAsync("选择 CSV 或 Excel (.xlsx) 设备机器码表格", ".xlsx", ".csv");
            if (picked == null)
            {
                return;
            }

            _importedTableBytes = picked.Bytes;
            TableFileName = picked.FileName;
            LoadTabularSheet(picked.Bytes, picked.FileName, sheetName: null);
        }
        catch (Exception ex)
        {
            SetStatus("读取表格文件失败：" + ex.Message, StatusKind.Error);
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
            SetStatus("请先选定一个产品方案，再保存列映射预设。", StatusKind.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedTableMachineColumn))
        {
            SetStatus("请先选择“机器码列”再保存映射预设。", StatusKind.Warning);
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
            SetStatus($"已将当前列映射保存到方案「{profile.Name}」，下次导入同名表头表格将自动匹配。", StatusKind.Success);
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
            SetStatus($"表格「{fileName}」没有读取到有效表头行。", StatusKind.Warning);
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

        RebuildTablePreview();
        var hitHint = suggestion.MatchedSavedPreset
            ? $"（已自动命中方案保存的列映射「{suggestion.MatchedPresetName}」）"
            : "（已自动猜测列映射，可展开微调并保存到方案）";
        SetStatus($"已载入表格「{fileName}」共 {data.Rows.Count} 行{hitHint}。", StatusKind.Success);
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
                    RebuildTablePreview));
            }
        }

        OnPropertyChanged(nameof(HasTableClaimMappings));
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

        var mapping = BuildCurrentImportMappingPreset();
        var preview = TabularBatchImportService.BuildPreviewRows(_importedTableData, mapping, ActiveScopePreset);

        TablePreviewRows.Clear();
        foreach (var row in preview)
        {
            TablePreviewRows.Add(new TabularPreviewRowItem(row, NotifyTableCountsChanged));
        }

        var ready = preview.Count(r => r.Status == TabularImportRowStatus.Ready);
        var blank = preview.Count(r => r.Status == TabularImportRowStatus.SkippedEmptyMachineCode);
        var dup = preview.Count(r => r.Status == TabularImportRowStatus.DuplicateMachineCode);
        var invalid = preview.Count(r => r.Status == TabularImportRowStatus.InvalidMachineCode);

        TableImportSummary = $"共 {preview.Count} 行：就绪 {ready} 台 · 空码跳过 {blank} · 重复 {dup} · 无效 {invalid}";
        NotifyTableCountsChanged();
    }

    private void NotifyTableCountsChanged()
    {
        OnPropertyChanged(nameof(SelectedTableReadyCount));
        OnPropertyChanged(nameof(ChecklistMachineText));
        OnPropertyChanged(nameof(GenerateButtonText));
        OnPropertyChanged(nameof(CanGenerateLicense));
    }

    [RelayCommand]
    private void ClearMachineCode()
    {
        Workspace.SerialNo = string.Empty;
        SetStatus("已清空目标机器码。", StatusKind.Info);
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
        SetStatus($"已移除 {removed} 条重复机器码。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task OpenPrivateKeyAsync()
    {
        var text = await _files.PickTextFileAsync("选择私钥 PEM 文件（临时载入）");
        if (text == null)
        {
            return;
        }

        var check = RsaKeyValidator.ValidatePrivateKeyPem(text);
        if (!check.IsValid)
        {
            SetStatus(check.Error ?? "私钥 PEM 文件格式无效。", StatusKind.Error);
            return;
        }

        _applyingKeyRecord = true;
        _suppressKeySelectionApply = true;
        try
        {
            Workspace.PrivateKey = text.Trim();
            Workspace.ActiveKeyId = null;
            Workspace.ActiveKeyName = "临时导入私钥 PEM";
            SelectedKeyRecord = null;
            if (string.IsNullOrWhiteSpace(Workspace.PublicKey))
            {
                Workspace.PublicKey = RsaKeyValidator.DerivePublicKeyPem(text);
            }
        }
        finally
        {
            _suppressKeySelectionApply = false;
            _applyingKeyRecord = false;
        }

        SetStatus($"已临时载入 {check.KeySizeBits} 位私钥 PEM（未入库；如需长期加密保存与备份，请前往“密钥管理”导入）。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task OpenPublicKeyAsync()
    {
        var text = await _files.PickTextFileAsync("选择公钥 PEM 文件（临时载入）");
        if (text == null)
        {
            return;
        }

        var check = RsaKeyValidator.ValidatePublicKeyPem(text);
        if (!check.IsValid)
        {
            SetStatus(check.Error ?? "公钥 PEM 文件格式无效。", StatusKind.Error);
            return;
        }

        Workspace.PublicKey = text.Trim();
        SetStatus($"已临时载入 {check.KeySizeBits} 位校验公钥 PEM。", StatusKind.Success);
    }

    [RelayCommand]
    private void SetDuration(string? monthsText)
    {
        if (!int.TryParse(monthsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var months)
            || months <= 0)
        {
            return;
        }

        var range = ValidityDateRules.ComputeDuration(
            Workspace.StartDate,
            months,
            renewalBaseEndDate: _renewalBaseEndDate);
        Workspace.IsPermanent = false;
        Workspace.StartDate = range.StartDate;
        Workspace.EndDate = range.EndDate;
        ActiveDurationKey = months.ToString(CultureInfo.InvariantCulture);
        NotifyDurationStates();
        SetStatus(
            range.IsExtendedFromPriorEnd && range.PriorEndDate.HasValue
                ? $"已基于原到期日 {range.PriorEndDate.Value:yyyy-MM-dd} 顺延至 {range.EndDate:yyyy-MM-dd}（起始 {range.StartDate:yyyy-MM-dd} 立即生效）。"
                : $"有效期已设为 {range.StartDate:yyyy-MM-dd} 至 {range.EndDate:yyyy-MM-dd}。",
            StatusKind.Info);
    }

    [RelayCommand]
    private void SetPermanent()
    {
        Workspace.IsPermanent = true;
        Workspace.LicenseType = LicenseTypes.Official;
        ActiveDurationKey = "permanent";
        NotifyDurationStates();
        SetStatus("已设为永久正式授权。", StatusKind.Info);
    }

    [RelayCommand]
    private async Task GenerateLicenseAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Workspace.PrivateKey))
        {
            SetStatus("请先选择或导入签发私钥。", StatusKind.Warning);
            return;
        }

        var privCheck = RsaKeyValidator.ValidatePrivateKeyPem(Workspace.PrivateKey);
        if (!privCheck.IsValid)
        {
            SetStatus(privCheck.Error ?? "当前签发私钥格式无效。", StatusKind.Error);
            return;
        }

        if (HasWarnDaysError)
        {
            SetStatus("提前预警天数格式无效：" + WarnDaysError, StatusKind.Warning);
            return;
        }

        if (!ValidityDateRules.IsDateRangeValid(Workspace.StartDate, Workspace.EndDate, Workspace.IsPermanent))
        {
            SetStatus("授权终止日期不能早于起始日期。", StatusKind.Warning);
            return;
        }

        var baseClaimsResult = ValidateActiveClaims();
        if (!baseClaimsResult.IsValid)
        {
            IsClaimsExpanded = true;
            var firstErr = baseClaimsResult.Errors[0].Message;
            SetStatus($"扩展 Claims 校验未通过，已阻止签发：{firstErr}", StatusKind.Error, autoDismiss: false);
            return;
        }

        // 构造待签发目标队列（兼容普通文本多行与表格按行差异化 Claims 模式）
        var issueItems = new List<(string TargetLabel, string MachineCode, string MachineHash, Dictionary<string, string> Claims)>();
        var skippedDuplicates = 0;

        if (IsTableImportActive)
        {
            var selectedRows = TablePreviewRows.Where(r => r.IsSelected && r.IsReady).ToList();
            if (selectedRows.Count == 0)
            {
                SetStatus("请在表格导入预览中至少勾选 1 台就绪设备。", StatusKind.Warning);
                return;
            }

            var preset = ActiveScopePreset;
            foreach (var rowItem in selectedRows)
            {
                var row = rowItem.Row;
                // 逐行按四层优先级合并：方案默认 < 客户默认 < 当前表单基础值 < 表格单行覆写
                var merged = new Dictionary<string, string>(baseClaimsResult.Claims, StringComparer.OrdinalIgnoreCase);
                foreach (var ov in row.ClaimOverrides)
                {
                    merged[ov.Key] = ov.Value;
                }

                var rowCheck = ClaimsSchemaEngine.ValidateAndBuild(preset, merged);
                if (!rowCheck.IsValid)
                {
                    SetStatus(
                        $"表格第 {row.SourceRowNumber} 行（{row.TargetLabel}）扩展 Claims 校验失败：{rowCheck.Errors[0].Message}",
                        StatusKind.Error,
                        autoDismiss: false);
                    return;
                }

                issueItems.Add((row.TargetLabel, row.MachineCode, row.MachineHash, rowCheck.Claims));
            }
        }
        else
        {
            var batch = MachineCodeBatchParser.Parse(Workspace.SerialNo);
            if (batch.TotalNonEmptyCount == 0)
            {
                SetStatus("请先填入或导入至少一条目标机器码（UGM3）。", StatusKind.Warning);
                return;
            }

            if (batch.InvalidCount > 0)
            {
                SetStatus($"存在 {batch.InvalidCount} 行无效机器码（{InvalidLinesDetail}），请修正后再签发。", StatusKind.Warning);
                return;
            }

            skippedDuplicates = batch.DuplicateCount;
            foreach (var line in batch.ValidUniqueLines)
            {
                issueItems.Add((line.TargetLabel, line.MachineCode, line.MachineHash, baseClaimsResult.Claims));
            }
        }

        try
        {
            IsBusy = true;
            VerificationReport = string.Empty;
            var (startUtc, endUtc) = ValidityDateRules.ToUtcBounds(Workspace.StartDate, Workspace.EndDate, Workspace.IsPermanent);

            var issuedTokens = await Task.Run(() =>
            {
                var list = new List<string>(issueItems.Count);
                foreach (var item in issueItems)
                {
                    var request = new LicenseIssueRequest
                    {
                        MachineCode = item.MachineCode,
                        Product = Workspace.Product,
                        Scope = Workspace.Scope,
                        Type = Workspace.LicenseType,
                        IsPermanent = Workspace.IsPermanent,
                        StartTime = startUtc,
                        EndTime = endUtc,
                        WarnDays = Math.Max(0, Workspace.WarnDays),
                        Customer = Workspace.Customer,
                        Claims = item.Claims,
                    };
                    list.Add(Signer.IssueLicense(request, Workspace.PrivateKey));
                }

                return list;
            });

            var output = string.Join(Environment.NewLine, issuedTokens);
            Workspace.LicenseCode = output;
            await _files.SaveAppDataTextAsync(LicenseFileName, output);

            // 生成交付产物列表（供 .lic / .zip / .xlsx 多形态导出使用）
            var now = DateTimeOffset.UtcNow;
            var artifacts = new List<IssuedLicenseArtifact>(issuedTokens.Count);
            for (var i = 0; i < issuedTokens.Count; i++)
            {
                var token = issuedTokens[i];
                var item = issueItems[i];
                var payload = Signer.ParseLicense(token);
                var licId = !string.IsNullOrWhiteSpace(payload?.LicenseId) ? payload.LicenseId : Guid.NewGuid().ToString("N");
                artifacts.Add(new IssuedLicenseArtifact(
                    i + 1,
                    item.TargetLabel,
                    licId,
                    Workspace.Product.Trim(),
                    Workspace.Customer.Trim(),
                    Workspace.Scope,
                    Workspace.LicenseType,
                    Workspace.IsPermanent,
                    startUtc,
                    endUtc,
                    item.MachineCode,
                    item.MachineHash,
                    new Dictionary<string, string>(item.Claims, StringComparer.OrdinalIgnoreCase),
                    token));
            }

            _lastIssuedArtifacts = artifacts;

            // 自动写入签发台账（除非勾选“本次仅测试签发”）
            var ledgerRecorded = false;
            string? ledgerWarning = null;
            if (!SkipLedgerRecording)
            {
                try
                {
                    var keyFp = RsaKeyValidator.ComputePublicKeyFingerprint(
                        !string.IsNullOrWhiteSpace(Workspace.PublicKey) ? Workspace.PublicKey : Workspace.PrivateKey);

                    IssuanceBatch? ledgerBatch = artifacts.Count > 1
                        ? new IssuanceBatch
                        {
                            Id = Guid.NewGuid(),
                            ProductProfileId = Workspace.ActiveProductProfileId,
                            ProductCode = Workspace.Product.Trim(),
                            CustomerId = Workspace.ActiveCustomerId,
                            CustomerName = Workspace.Customer.Trim(),
                            Scope = Workspace.Scope,
                            LicenseType = Workspace.LicenseType,
                            ItemCount = artifacts.Count,
                            Note = IsRenewalMode
                                ? "台账批量续期"
                                : (IsTableImportActive ? $"表格批量签发：{TableFileName}" : string.Empty),
                            IssuedAtUtc = now,
                            CreatedAtUtc = now,
                            UpdatedAtUtc = now,
                        }
                        : null;

                    var ledgerRecords = new List<IssuanceRecord>(artifacts.Count);
                    foreach (var art in artifacts)
                    {
                        var payload = Signer.ParseLicense(art.LicenseToken);
                        _renewalSourceRecordByMachineCode.TryGetValue(art.MachineCode, out var renewedFromId);

                        ledgerRecords.Add(new IssuanceRecord
                        {
                            Id = Guid.NewGuid(),
                            BatchId = ledgerBatch?.Id,
                            LicenseId = art.LicenseId,
                            ProductProfileId = Workspace.ActiveProductProfileId,
                            ProductCode = art.ProductCode,
                            CustomerId = Workspace.ActiveCustomerId,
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
                            RenewedFromRecordId = renewedFromId == Guid.Empty ? null : renewedFromId,
                            Notes = IsRenewalMode ? "续期签发" : (IsTableImportActive ? $"来源表格：{TableFileName}" : string.Empty),
                            CreatedAtUtc = now,
                            UpdatedAtUtc = now,
                        });
                    }

                    await _ledgerStore.RecordIssuanceAsync(ledgerBatch, ledgerRecords);
                    ledgerRecorded = true;
                }
                catch (Exception ledgerEx)
                {
                    ledgerWarning = "签发成功，但写入签发台账失败：" + ledgerEx.Message;
                }
            }

            if (IsRenewalMode)
            {
                ExitRenewalMode();
            }

            LicenseOutputBadge = artifacts.Count == 1
                ? "已生成 1 份 UGL3 授权"
                : $"已批量生成 {artifacts.Count} 份 UGL3 授权";

            var dedupSuffix = skippedDuplicates > 0 ? $"（已自动去重跳过 {skippedDuplicates} 条重复机器码）" : string.Empty;
            var ledgerSuffix = ledgerRecorded ? "，已记入签发台账" : (SkipLedgerRecording ? "（测试模式未入台账）" : string.Empty);

            if (!string.IsNullOrEmpty(ledgerWarning))
            {
                SetStatus(ledgerWarning, StatusKind.Warning, autoDismiss: false);
            }
            else
            {
                var successMsg = artifacts.Count == 1
                    ? $"授权已生成{dedupSuffix}{ledgerSuffix}，可复制或规范另存为 .lic / .zip / 对照表。"
                    : $"已批量生成 {artifacts.Count} 份授权码{dedupSuffix}{ledgerSuffix}，支持合并 .lic、分设备 .zip 与 Excel 对照表交付。";
                SetStatus(successMsg, StatusKind.Success);

                if (ledgerRecorded)
                {
                    var backupRes = await _backupCoordinator.AutoBackupIfEnabledAsync();
                    if (backupRes is { Success: false })
                    {
                        SetStatus($"{successMsg} 但 WebDAV 自动备份失败：{backupRes.Message}", StatusKind.Warning, autoDismiss: false);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            SetStatus("生成授权失败：" + ex.Message, StatusKind.Error);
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
            SetStatus("请先生成或打开授权文件。", StatusKind.Warning);
            return;
        }

        try
        {
            var artifacts = ResolveCurrentDeliveryArtifacts();
            var suggested = LicenseDeliveryPackager.BuildDefaultFileName(
                Workspace.Customer,
                Workspace.Product,
                Workspace.Scope,
                artifacts.Count > 0 ? artifacts.Count : 1,
                artifacts.Count == 1 ? artifacts[0].TargetLabel : null,
                ".lic");

            var saved = await _files.SaveTextFileAsync(suggested, Workspace.LicenseCode, "授权文件 (.lic)", ".lic");
            if (saved != null)
            {
                SetStatus(
                    OperatingSystem.IsWindows() ? $"已保存授权文件：{saved}" : $"已调起分享 / 导出：{suggested}",
                    StatusKind.Success);
            }
        }
        catch (Exception ex)
        {
            SetStatus("导出授权文件失败：" + ex.Message, StatusKind.Error);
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
            SetStatus("请先生成或打开有效授权码后再打包导出。", StatusKind.Warning);
            return;
        }

        try
        {
            IsBusy = true;
            var zipBytes = await Task.Run(() => LicenseDeliveryPackager.BuildPerDeviceZipBytes(artifacts));
            var suggested = LicenseDeliveryPackager.BuildDefaultFileName(
                Workspace.Customer,
                Workspace.Product,
                Workspace.Scope,
                artifacts.Count,
                artifacts.Count == 1 ? artifacts[0].TargetLabel : null,
                ".zip");

            var saved = await _files.SaveFileAsync(suggested, zipBytes, "分设备授权压缩包 (.zip)", ".zip");
            if (saved != null)
            {
                SetStatus(
                    OperatingSystem.IsWindows()
                        ? $"已导出分设备 ZIP 交付包（含 {artifacts.Count} 份独立 .lic 与 manifest.csv）：{saved}"
                        : $"已导出分设备 ZIP 交付包：{suggested}",
                    StatusKind.Success);
            }
        }
        catch (Exception ex)
        {
            SetStatus("导出分设备 ZIP 失败：" + ex.Message, StatusKind.Error);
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
            SetStatus("请先生成或打开有效授权码后再导出对照表。", StatusKind.Warning);
            return;
        }

        try
        {
            IsBusy = true;
            var excelBytes = await Task.Run(() => LicenseDeliveryPackager.BuildManifestExcelBytes(artifacts));
            var suggested = LicenseDeliveryPackager.BuildDefaultFileName(
                Workspace.Customer,
                Workspace.Product,
                Workspace.Scope,
                artifacts.Count,
                artifacts.Count == 1 ? artifacts[0].TargetLabel : null,
                ".xlsx");

            var saved = await _files.SaveFileAsync(suggested, excelBytes, "授权对照清单 (.xlsx)", ".xlsx");
            if (saved != null)
            {
                SetStatus(
                    OperatingSystem.IsWindows()
                        ? $"已导出 Excel 结果对照表（共 {artifacts.Count} 条）：{saved}"
                        : $"已导出 Excel 结果对照表：{suggested}",
                    StatusKind.Success);
            }
        }
        catch (Exception ex)
        {
            SetStatus("导出 Excel 对照表失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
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

        // 若用户直接打开或粘贴了历史授权码，实时反解生成交付产物清单，同样支持 .zip / .xlsx 导出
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

    [RelayCommand]
    private async Task OpenLicenseAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var text = await _files.PickTextFileAsync("选择授权文件 (.lic)");
        if (text == null)
        {
            return;
        }

        ApplyReverseParsedLicense(text, fromFile: true);
    }

    [RelayCommand]
    private void ParsePastedLicense()
    {
        if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
        {
            SetStatus("请先在右侧授权码框粘贴 UGL3 授权码，再点击“反解回填”。", StatusKind.Warning);
            return;
        }

        ApplyReverseParsedLicense(Workspace.LicenseCode, fromFile: false);
    }

    private void ApplyReverseParsedLicense(string rawText, bool fromFile)
    {
        try
        {
            var parsed = LicenseVerificationService.ReverseParse(rawText, Workspace.PublicKey, KeyRecords);
            if (!parsed.Success || parsed.PrimaryPayload == null)
            {
                SetStatus(parsed.Error ?? "授权码解析失败。", StatusKind.Error);
                return;
            }

            var payload = parsed.PrimaryPayload;
            VerificationReport = string.Empty;
            Workspace.LicenseCode = rawText.Trim();

            // 自动匹配本机产品方案与客户档案（静默更新下拉，不覆盖旧授权里的原始 Claims）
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

            // 按解析出的原始 Claims 精确回填（兼顾结构化与纯文本）
            ApplyActiveScopePresetAndRebuildClaims(applyScopeDefaults: false, explicitClaimsOverride: payload.Claims ?? new Dictionary<string, string>());

            // 自动载入匹配公钥方便直接继续校验
            if (parsed.MatchedKey != null && string.IsNullOrWhiteSpace(Workspace.PublicKey))
            {
                Workspace.PublicKey = parsed.MatchedKey.PublicKey.Trim();
            }

            Workspace.SerialNo = string.Join(Environment.NewLine, parsed.ReconstructedMachineCodes);

            LicenseOutputBadge = parsed.SignatureVerified
                ? $"已解析 {parsed.TokenCount} 份 · 签名有效"
                : $"已解析 {parsed.TokenCount} 份 · 待验签";

            var keyMsg = parsed.SignatureVerified
                ? (parsed.MatchedKey != null ? $"（已自动匹配密钥「{parsed.MatchedKey.Name}」验签通过）" : "（当前公钥验签通过）")
                : "（本机密钥库未匹配到对应验签公钥）";

            var actionName = fromFile ? "授权文件已载入并回填表单" : "已从授权码反解并回填表单";
            SetStatus(
                parsed.TokenCount == 1
                    ? $"{actionName}{keyMsg}。"
                    : $"{actionName}（共 {parsed.TokenCount} 份，已还原全部机器码，表单按首条配置回填）{keyMsg}。",
                parsed.SignatureVerified ? StatusKind.Success : StatusKind.Warning);
        }
        catch (Exception ex)
        {
            SetStatus("反解授权码失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private void TestLicense()
    {
        var result = LicenseVerificationService.VerifyDetailed(
            Workspace.LicenseCode,
            Workspace.PublicKey,
            KeyRecords,
            expectedProduct: Workspace.Product,
            expectedScope: Workspace.Scope,
            targetMachineCodesText: Workspace.SerialNo);

        if (!string.IsNullOrEmpty(result.Error))
        {
            IsKeyAdvancedExpanded = true;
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
            result.AllPassed ? result.SummaryText : $"校验完成：{result.PassedCount}/{result.TotalCount} 份通过，请查看右侧校验报告。",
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
        SetStatus("校验报告已复制到剪贴板。", StatusKind.Success);
    }

    [RelayCommand]
    private void CloseVerificationReport()
    {
        VerificationReport = string.Empty;
    }

    [RelayCommand]
    private async Task CopyLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
        {
            SetStatus("没有可复制的授权码。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(Workspace.LicenseCode);
        SetStatus("授权码已复制到剪贴板。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task CopySerialNoAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.SerialNo))
        {
            SetStatus("没有可复制的机器码。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(Workspace.SerialNo);
        SetStatus("机器码已复制到剪贴板。", StatusKind.Success);
    }

    private void RefreshAllDerivedState()
    {
        SyncOptionPickersFromWorkspace();
        UpdateMachineCodeState(Workspace.SerialNo);
        ValidateActiveClaims();
        ActiveDurationKey = Workspace.IsPermanent ? "permanent" : MatchDurationPreset();
        NotifyTemplateStates();
        NotifyDurationStates();
        OnPropertyChanged(nameof(HasPrivateKey));
        OnPropertyChanged(nameof(HasPublicKey));
        OnPropertyChanged(nameof(HasSerialNo));
        OnPropertyChanged(nameof(HasLicenseCode));
        OnPropertyChanged(nameof(ActivePrivateKeyStatusText));
        OnPropertyChanged(nameof(ActivePublicKeyStatusText));
        OnPropertyChanged(nameof(ValiditySummaryText));
        OnPropertyChanged(nameof(IsDateRangeValid));
        OnPropertyChanged(nameof(DateRangeErrorText));
        OnPropertyChanged(nameof(ChecklistMachineText));
        OnPropertyChanged(nameof(ChecklistConfigText));
        OnPropertyChanged(nameof(GenerateButtonText));
        OnPropertyChanged(nameof(HasKeyProfileMismatch));
        OnPropertyChanged(nameof(KeyProfileMismatchText));
        OnPropertyChanged(nameof(CanGenerateLicense));
    }

    private void SyncOptionPickersFromWorkspace()
    {
        _syncingOptionSelection = true;
        try
        {
            var matchedScope = ScopeOptions.FirstOrDefault(o =>
                string.Equals(o.Value, Workspace.Scope, StringComparison.OrdinalIgnoreCase)) ?? ScopeOptions[0];
            if (!Equals(SelectedScopeOption, matchedScope))
            {
                SelectedScopeOption = matchedScope;
            }

            var matchedType = LicenseTypeOptions.FirstOrDefault(o =>
                string.Equals(o.Value, Workspace.LicenseType, StringComparison.OrdinalIgnoreCase)) ?? LicenseTypeOptions[0];
            if (!Equals(SelectedLicenseTypeOption, matchedType))
            {
                SelectedLicenseTypeOption = matchedType;
            }
        }
        finally
        {
            _syncingOptionSelection = false;
        }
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
            MachineCodeSummary = "尚未加载机器码（支持单条、多行或「设备标签,UGM3」批量粘贴）。";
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
                InvalidLinesDetail = only.Error ?? $"第 {only.LineNumber} 行格式无法识别（需要 UGM3. 开头）。";
                MachineCodeSummary = "机器码格式无效，请检查是否粘贴完整。";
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
                MachineCodeSummary = $"{labelPrefix}有效机器码 · 参与硬件 {only.Detail.Components.Count} 项（{only.Detail.MatchRequirementText}）：{only.Detail.ComponentSummary}";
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
                    ? $"批量模式：已识别 {batch.ValidUniqueLines.Count} 台唯一有效机器码，另检测到 {batch.DuplicateCount} 条重复行。"
                    : $"批量模式：已识别 {batch.ValidUniqueLines.Count} 台有效 UGM3 机器码，将一次性批量签发。";
            }
            else
            {
                var shown = string.Join("、", batch.InvalidLines.Take(5).Select(l => l.LineNumber));
                var more = batch.InvalidCount > 5 ? $" 等 {batch.InvalidCount} 行" : string.Empty;
                InvalidLinesDetail = $"第 {shown}{more} 行格式无效（需以 UGM3. 开头，已按编辑器真实行号定位）。";
                MachineCodeSummary = $"批量模式：共 {batch.TotalNonEmptyCount} 行，有效唯一 {batch.ValidUniqueLines.Count} 台，无效 {batch.InvalidCount} 行。";
            }

            if (batch.DuplicateCount > 0)
            {
                var dupPreview = string.Join("、", batch.DuplicateLines.Take(4).Select(d => $"第 {d.LineNumber} 行（同第 {d.DuplicateOfLineNumber} 行）"));
                var moreDup = batch.DuplicateCount > 4 ? $" 等 {batch.DuplicateCount} 条" : string.Empty;
                DuplicateWarningText = $"⚠ 检测到重复机器码：{dupPreview}{moreDup}（可点“去重”清理，签发时亦会自动跳过重复项）。";
            }
            else
            {
                DuplicateWarningText = string.Empty;
            }
        }

        OnPropertyChanged(nameof(ChecklistMachineText));
        OnPropertyChanged(nameof(GenerateButtonText));
        OnPropertyChanged(nameof(CanGenerateLicense));
    }

    private ClaimsBuildResult UpdateClaimsStateFromRawText(string? text)
    {
        var result = ClaimsSchemaEngine.ParseRawClaimsStrict(text, ActiveScopePreset);
        HasClaimsBlockingError = !result.IsValid;
        if (!result.IsValid)
        {
            ClaimsHeaderText = $"扩展 Claims（存在 {result.Errors.Count} 处错误）";
            ClaimsValidationHint = "⚠ " + string.Join("；", result.Errors.Take(3).Select(e => e.Message))
                + (result.Errors.Count > 3 ? $" 等 {result.Errors.Count} 处错误（修正后方可签发）" : "（修正后方可签发）");
            OnPropertyChanged(nameof(CanGenerateLicense));
            return result;
        }

        var emptyValueKeys = ExtractEmptyValueClaimKeys(text);
        ClaimsHeaderText = result.Claims.Count > 0
            ? $"扩展 Claims（{result.Claims.Count} 项生效）"
            : "扩展 Claims（可选）";
        ClaimsValidationHint = emptyValueKeys.Count > 0
            ? $"提示：{string.Join("、", emptyValueKeys.Take(3))} 留空，签发时将自动省略不写入。"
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
            if (eq > 0 && line[(eq + 1)..].Trim().Length == 0)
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
        int[] candidates = [1, 2, 3, 6, 12];
        foreach (var m in candidates)
        {
            if (start.AddMonths(m) == end)
            {
                return m.ToString(CultureInfo.InvariantCulture);
            }
        }

        return string.Empty;
    }

    private void NotifyTemplateStates()
    {
        OnPropertyChanged(nameof(IsStandaloneTemplate));
        OnPropertyChanged(nameof(IsServerTemplate));
        OnPropertyChanged(nameof(IsDeviceTemplate));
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
}
