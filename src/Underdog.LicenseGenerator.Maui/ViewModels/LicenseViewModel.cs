using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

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
    private readonly IPreferenceStore _preferences;
    private readonly WorkspaceInitializer _workspaceInitializer;
    private bool _initialized;
    private bool _suppressKeySelectionApply;
    private bool _applyingKeyRecord;
    private bool _syncingOptionSelection;
    private bool _syncingWarnDays;

    public LicenseViewModel(
        IFileService files,
        IKeyStore keyStore,
        IPreferenceStore preferences,
        WorkspaceInitializer workspaceInitializer,
        LicenseWorkspace workspace)
    {
        _files = files;
        _keyStore = keyStore;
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

        Workspace.PropertyChanged += OnWorkspacePropertyChanged;
        RefreshAllDerivedState();
    }

    protected override void OnBusyStateChanged(bool isBusy)
    {
        OnPropertyChanged(nameof(CanGenerateLicense));
    }

    public LicenseWorkspace Workspace { get; }

    public ObservableCollection<KeyRecord> KeyRecords { get; } = new();

    public NamedOption[] ScopeOptions { get; }

    public NamedOption[] LicenseTypeOptions { get; }

    [ObservableProperty]
    public partial KeyRecord? SelectedKeyRecord { get; set; }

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
        : "未配公钥（仅校验时需用，不影响签发）";

    public string ValiditySummaryText => Workspace.IsPermanent
        ? "永久正式授权（忽略终止日期）"
        : $"{Workspace.StartDate:yyyy-MM-dd} 至 {Workspace.EndDate:yyyy-MM-dd}";

    public bool IsDateRangeValid => ValidityDateRules.IsDateRangeValid(Workspace.StartDate, Workspace.EndDate, Workspace.IsPermanent);

    public string DateRangeErrorText => IsDateRangeValid ? string.Empty : "终止日期不能早于起始日期。";

    public bool CanGenerateLicense =>
        IsNotBusy
        && IsMachineCodeReady
        && HasPrivateKey
        && !HasWarnDaysError
        && IsDateRangeValid
        && !HasClaimsBlockingError;

    public string ChecklistMachineText => ValidMachineCodeCount == 0
        ? (InvalidMachineCodeCount > 0 ? $"机器码无效（{InvalidMachineCodeCount} 行错误）" : "待填入目标机器码（UGM3）")
        : (InvalidMachineCodeCount > 0
            ? $"有效 {ValidMachineCodeCount} 台，{InvalidMachineCodeCount} 行格式无效"
            : (ValidMachineCodeCount == 1
                ? (DuplicateMachineCodeCount > 0 ? $"已就绪 · 1 台唯一机器码（含 {DuplicateMachineCodeCount} 条重复将自动去重）" : "已就绪 · 1 台有效机器码")
                : (DuplicateMachineCodeCount > 0 ? $"已就绪 · 批量 {ValidMachineCodeCount} 台唯一（另含 {DuplicateMachineCodeCount} 条重复）" : $"已就绪 · 批量 {ValidMachineCodeCount} 台")));

    public string ChecklistConfigText =>
        $"{SelectedScopeOption.Label} · {SelectedLicenseTypeOption.Label} · {(Workspace.IsPermanent ? "永久有效" : $"{Workspace.StartDate:yyyy-MM-dd} ~ {Workspace.EndDate:yyyy-MM-dd}")}";

    public string GenerateButtonText => ValidMachineCodeCount > 1
        ? $"批量生成 {ValidMachineCodeCount} 份授权"
        : "生成授权";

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
                OnPropertyChanged(nameof(CanGenerateLicense));
                break;

            case nameof(LicenseWorkspace.PublicKey):
            case nameof(LicenseWorkspace.ActiveKeyName):
                OnPropertyChanged(nameof(HasPrivateKey));
                OnPropertyChanged(nameof(HasPublicKey));
                OnPropertyChanged(nameof(ActivePrivateKeyStatusText));
                OnPropertyChanged(nameof(ActivePublicKeyStatusText));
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
                UpdateClaimsState(Workspace.ClaimsText);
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

            // 恢复上次选中的签发密钥偏好（重启不再清零）
            if (!Workspace.ActiveKeyId.HasValue && string.IsNullOrWhiteSpace(Workspace.PrivateKey))
            {
                var savedKeyId = await _preferences.GetAsync(PreferenceKeys.LastActiveKeyId);
                if (Guid.TryParse(savedKeyId, out var parsedId))
                {
                    Workspace.ActiveKeyId = parsedId;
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
                else if (preferredId.HasValue && KeyRecords.Count > 0 && string.IsNullOrWhiteSpace(Workspace.PrivateKey))
                {
                    // 上次记忆的密钥已被删除，回退选中首条含私钥记录。
                    var firstWithPrivate = KeyRecords.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.PrivateKey))
                        ?? KeyRecords[0];
                    SelectedKeyRecord = firstWithPrivate;
                    _suppressKeySelectionApply = false;
                    ApplyRecordForSigning(firstWithPrivate, silent: true);
                }
                else if (KeyRecords.Count > 0 && string.IsNullOrWhiteSpace(Workspace.PrivateKey))
                {
                    // 首次启动且未加载任何私钥时，自动选中并应用第一条带私钥的记录，减少操作步骤。
                    var firstWithPrivate = KeyRecords.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.PrivateKey))
                        ?? KeyRecords[0];
                    SelectedKeyRecord = firstWithPrivate;
                    _suppressKeySelectionApply = false;
                    ApplyRecordForSigning(firstWithPrivate, silent: true);
                }
                else
                {
                    // 修复历史缺陷：外部临时 PEM 或无匹配密钥时绝不假选中 KeyRecords[0]，避免视觉与实际私钥错位。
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
        }
        catch (Exception ex)
        {
            SetStatus("加载密钥记录失败：" + ex.Message, StatusKind.Error);
        }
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
                // 同步更新对应公钥（无公钥则清空旧公钥，避免跨密钥误校验）。
                Workspace.PublicKey = hasPub ? record.PublicKey.Trim() : string.Empty;
            }
            finally
            {
                _applyingKeyRecord = false;
            }

            _ = SaveLastActiveKeyPreferenceAsync(record.Id);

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
            // 记录仅包含公钥：不覆盖已有签发私钥，仅填入校验公钥。
            Workspace.PublicKey = record.PublicKey.Trim();
            if (!silent)
            {
                SetStatus($"“{record.Name}”仅含公钥，已载入用于校验；签发授权请选用含私钥的记录。", StatusKind.Warning);
            }
        }
    }

    private async Task SaveLastActiveKeyPreferenceAsync(Guid keyId)
    {
        try
        {
            await _preferences.SetAsync(PreferenceKeys.LastActiveKeyId, keyId.ToString("D"));
        }
        catch
        {
            // 偏好写入失败不影响当前签发操作。
        }
    }

    [RelayCommand]
    private void ToggleKeyAdvanced()
    {
        IsKeyAdvancedExpanded = !IsKeyAdvancedExpanded;
    }

    [RelayCommand]
    private void ToggleClaims()
    {
        IsClaimsExpanded = !IsClaimsExpanded;
    }

    [RelayCommand]
    private Task NavigateToKeysAsync()
        => AppShell.NavigateToSectionAsync("keys");

    [RelayCommand]
    private async Task ApplyTemplateAsync(string? template)
    {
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

            _ = SaveLastActiveKeyPreferenceAsync(record.Id);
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

        Workspace.SerialNo = text.Trim();
        SetStatus("机器码文件已加载。", StatusKind.Success);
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

    /// <summary>快捷设置授权期限：起始取今天（或已选未来起始），终止 = 起始 + N 个月。</summary>
    [RelayCommand]
    private void SetDuration(string? monthsText)
    {
        if (!int.TryParse(monthsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var months)
            || months <= 0)
        {
            return;
        }

        var range = ValidityDateRules.ComputeDuration(Workspace.StartDate, months);
        Workspace.IsPermanent = false;
        Workspace.StartDate = range.StartDate;
        Workspace.EndDate = range.EndDate;
        ActiveDurationKey = months.ToString(CultureInfo.InvariantCulture);
        NotifyDurationStates();
        SetStatus($"有效期已设为 {range.StartDate:yyyy-MM-dd} 至 {range.EndDate:yyyy-MM-dd}。", StatusKind.Info);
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

        var claimsResult = ClaimsSchemaEngine.ParseRawClaimsStrict(Workspace.ClaimsText);
        if (!claimsResult.IsValid)
        {
            IsClaimsExpanded = true;
            var firstErr = claimsResult.Errors[0].Message;
            SetStatus($"扩展 Claims 存在格式错误，已阻止签发：{firstErr}", StatusKind.Error, autoDismiss: false);
            return;
        }

        try
        {
            IsBusy = true;
            VerificationReport = string.Empty;
            var claims = claimsResult.Claims;
            var (startUtc, endUtc) = ValidityDateRules.ToUtcBounds(Workspace.StartDate, Workspace.EndDate, Workspace.IsPermanent);
            var targetLines = batch.ValidUniqueLines;

            var issuedTokens = await Task.Run(() =>
            {
                var list = new List<string>(targetLines.Count);
                foreach (var item in targetLines)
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
                        Claims = claims,
                    };
                    list.Add(Signer.IssueLicense(request, Workspace.PrivateKey));
                }

                return list;
            });

            var output = string.Join(Environment.NewLine, issuedTokens);
            Workspace.LicenseCode = output;
            await _files.SaveAppDataTextAsync(LicenseFileName, output);

            LicenseOutputBadge = issuedTokens.Count == 1
                ? "已生成 1 份 UGL3 授权"
                : $"已批量生成 {issuedTokens.Count} 份 UGL3 授权";

            var dedupSuffix = batch.DuplicateCount > 0 ? $"（已自动去重跳过 {batch.DuplicateCount} 条重复机器码）" : string.Empty;
            SetStatus(
                issuedTokens.Count == 1
                    ? $"授权已生成{dedupSuffix}，可直接点击“复制授权码”或“分享 / 导出文件”。"
                    : $"已批量生成 {issuedTokens.Count} 份授权码{dedupSuffix}，可直接复制或导出交付。",
                StatusKind.Success);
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
            await _files.ShareTextFileAsync(LicenseFileName, Workspace.LicenseCode, "分享/导出授权文件");
            SetStatus("已调起系统分享 / 导出面板。", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("分享失败：" + ex.Message, StatusKind.Error);
        }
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

        try
        {
            var lines = SplitNonEmptyLines(text);
            if (lines.Count == 0)
            {
                SetStatus("授权文件为空。", StatusKind.Error);
                return;
            }

            var payload = Signer.ParseLicense(lines[0]);
            if (payload == null)
            {
                SetStatus("授权文件无效（需要 v3 的 UGL3. 格式）。", StatusKind.Error);
                return;
            }

            VerificationReport = string.Empty;
            Workspace.LicenseCode = text.Trim();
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
            Workspace.ClaimsText = FormatClaims(payload.Claims);
            if (!string.IsNullOrWhiteSpace(Workspace.ClaimsText))
            {
                IsClaimsExpanded = true;
            }

            // 还原文件中所有有效授权对应的机器码（避免打开批量文件时丢失除第 1 行外的其余设备）。
            var verified = false;
            var resolvedCodes = new List<string>(lines.Count);
            for (var i = 0; i < lines.Count; i++)
            {
                string? code = null;
                if (i == 0 && !string.IsNullOrWhiteSpace(Workspace.PublicKey))
                {
                    var check = LicenseCore.VerifySignatureAndMetadata(lines[0], Workspace.PublicKey);
                    verified = check.SignatureValid;
                    code = check.SerialNoDetail?.SerialNo;
                }

                var itemPayload = i == 0 ? payload : Signer.ParseLicense(lines[i]);
                code ??= TryEncodeMachineCode(itemPayload?.Machine);
                if (!string.IsNullOrWhiteSpace(code))
                {
                    resolvedCodes.Add(code);
                }
            }

            Workspace.SerialNo = string.Join(Environment.NewLine, resolvedCodes);

            LicenseOutputBadge = verified
                ? $"已打开 {lines.Count} 份 · 签名有效"
                : $"已打开 {lines.Count} 份 · 待验签";

            var extra = !HasPublicKey
                ? "（未加载公钥，尚未校验签名；如需验签请展开高级区导入或选择含公钥记录）"
                : (verified ? "（公钥验签通过）" : "（当前公钥验签未通过，请确认公钥是否匹配）");

            SetStatus(
                lines.Count == 1
                    ? $"授权文件已载入并回填表单{extra}。"
                    : $"已载入 {lines.Count} 份授权（表单已回填首条配置）{extra}。",
                verified || !HasPublicKey ? StatusKind.Success : StatusKind.Warning);
        }
        catch (Exception ex)
        {
            SetStatus("加载授权文件失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private void TestLicense()
    {
        var lines = SplitNonEmptyLines(Workspace.LicenseCode);
        if (lines.Count == 0)
        {
            SetStatus("请先生成或打开授权文件。", StatusKind.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(Workspace.PublicKey))
        {
            IsKeyAdvancedExpanded = true;
            SetStatus("校验授权需要公钥：已在步骤 ② 展开高级区域，请导入公钥或选择含公钥的密钥记录。", StatusKind.Warning);
            return;
        }

        var builder = new StringBuilder();
        var validCount = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var result = LicenseCore.VerifySignatureAndMetadata(lines[i], Workspace.PublicKey);
            if (result.IsValid)
            {
                validCount++;
            }

            if (lines.Count > 1)
            {
                builder.AppendLine($"=== 第 {i + 1} 份（{(result.IsValid ? "有效" : "异常")}） ===");
            }

            builder.AppendLine(result.ToDisplayString());
            if (i < lines.Count - 1)
            {
                builder.AppendLine();
            }
        }

        var allValid = validCount == lines.Count;
        VerificationPassed = allValid;
        VerificationSummaryText = allValid
            ? $"✓ 全部校验通过（共 {lines.Count} 份）"
            : $"⚠ 通过 {validCount} / {lines.Count} 份，存在异常项";
        VerificationReport = builder.ToString().TrimEnd();
        LicenseOutputBadge = allValid
            ? $"校验通过（{lines.Count} 份）"
            : $"校验异常（{validCount}/{lines.Count}）";

        SetStatus(
            allValid ? $"签名与元数据校验通过（共 {lines.Count} 份）。" : $"校验完成：{validCount}/{lines.Count} 份通过，请查看右侧校验报告。",
            allValid ? StatusKind.Success : StatusKind.Error);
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
        UpdateClaimsState(Workspace.ClaimsText);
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
        if (batch.TotalNonEmptyCount == 0)
        {
            ValidMachineCodeCount = 0;
            InvalidMachineCodeCount = 0;
            DuplicateMachineCodeCount = 0;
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
                IsMachineCodeReady = false;
                HasMachineCodeError = true;
                InvalidLinesDetail = only.Error ?? $"第 {only.LineNumber} 行格式无法识别（需要 UGM3. 开头）。";
                MachineCodeSummary = "机器码格式无效，请检查是否粘贴完整。";
            }
            else
            {
                ValidMachineCodeCount = 1;
                InvalidMachineCodeCount = 0;
                IsMachineCodeReady = true;
                HasMachineCodeError = false;
                InvalidLinesDetail = string.Empty;
                var labelPrefix = string.IsNullOrEmpty(only.TargetLabel) ? string.Empty : $"[{only.TargetLabel}] ";
                MachineCodeSummary = $"{labelPrefix}有效机器码 · 参与硬件 {only.Detail.Components.Count} 项（{only.Detail.MatchRequirementText}）：{only.Detail.ComponentSummary}";
            }
        }
        else
        {
            ValidMachineCodeCount = batch.ValidUniqueLines.Count;
            InvalidMachineCodeCount = batch.InvalidCount;
            DuplicateMachineCodeCount = batch.DuplicateCount;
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

    private void UpdateClaimsState(string? text)
    {
        var result = ClaimsSchemaEngine.ParseRawClaimsStrict(text);
        HasClaimsBlockingError = !result.IsValid;
        if (!result.IsValid)
        {
            ClaimsHeaderText = $"扩展 Claims（存在 {result.Errors.Count} 处错误）";
            ClaimsValidationHint = "⚠ " + string.Join("；", result.Errors.Take(3).Select(e => e.Message))
                + (result.Errors.Count > 3 ? $" 等 {result.Errors.Count} 处错误（修正后方可签发）" : "（修正后方可签发）");
            return;
        }

        var emptyValueKeys = ExtractEmptyValueClaimKeys(text);
        ClaimsHeaderText = result.Claims.Count > 0
            ? $"扩展 Claims（{result.Claims.Count} 项生效）"
            : "扩展 Claims（可选）";
        ClaimsValidationHint = emptyValueKeys.Count > 0
            ? $"提示：{string.Join("、", emptyValueKeys.Take(3))} 留空，签发时将自动省略不写入。"
            : string.Empty;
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

    private static List<string> SplitNonEmptyLines(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? new List<string>()
            : text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();

    private static string FormatClaims(Dictionary<string, string>? claims)
    {
        if (claims == null || claims.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(Environment.NewLine, claims.Select(kv => $"{kv.Key}={kv.Value}"));
    }

    private static string? TryEncodeMachineCode(LicenseMachineInfo? machine)
    {
        if (machine == null || machine.Components == null || machine.Components.Count == 0)
        {
            return null;
        }

        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(machine);
            var b64Url = Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
            var candidate = "UGM3." + b64Url;
            return LicenseCore.GetSerialNoDetail(candidate) != null ? candidate : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
