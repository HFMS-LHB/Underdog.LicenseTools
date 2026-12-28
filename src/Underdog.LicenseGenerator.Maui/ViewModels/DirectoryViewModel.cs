using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed record KeyPickerOption(Guid? KeyId, string DisplayName, bool IsMissing = false);

public sealed record ClaimValueTypeOption(ClaimValueType Value, string Label);

public sealed record ScopeLicensePolicyOption(string Policy, string DefaultLicenseType, string Label);

public sealed record KnownClaimKeyItem(string Key, string DisplayText);

public sealed class SavedImportMappingItem
{
    public SavedImportMappingItem(ImportMappingPreset preset)
    {
        Preset = preset;
        Title = string.IsNullOrWhiteSpace(preset.Name) ? "表格列映射" : preset.Name;
        var scopeLabel = preset.Scope switch
        {
            LicenseScopes.Server => "C/S 服务端",
            LicenseScopes.Device => "C/S 设备端",
            _ => "单机软件",
        };
        var extraCols = preset.ClaimColumns?.Count ?? 0;
        Subtitle = $"{scopeLabel} · 机器码列：{preset.MachineCodeColumn}" + (extraCols > 0 ? $" · {extraCols} 项参数列" : string.Empty);
    }

    public ImportMappingPreset Preset { get; }
    public string Title { get; }
    public string Subtitle { get; }
}

public partial class EditableClaimPair : ObservableObject
{
    private readonly Action? _onChanged;

    public EditableClaimPair(string key = "", string value = "", Action? onChanged = null)
    {
        Key = key;
        Value = value;
        _onChanged = onChanged;
    }

    [ObservableProperty]
    public partial string Key { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; }

    partial void OnKeyChanged(string value) => _onChanged?.Invoke();
    partial void OnValueChanged(string value) => _onChanged?.Invoke();
}

public partial class EditableClaimSchemaRow : ObservableObject
{
    private readonly Action? _onChanged;
    private bool _initializing;

    public static ClaimValueTypeOption[] AllValueTypes { get; } =
    [
        new(ClaimValueType.String, "文本"),
        new(ClaimValueType.Integer, "整数"),
        new(ClaimValueType.Slug, "字母数字标识"),
        new(ClaimValueType.Enum, "下拉选项"),
        new(ClaimValueType.Boolean, "是/否"),
    ];

    public EditableClaimSchemaRow(Action? onChanged = null)
    {
        _onChanged = onChanged;
        _initializing = true;
        Key = string.Empty;
        Label = string.Empty;
        Description = string.Empty;
        SelectedValueType = AllValueTypes[0];
        DefaultValue = string.Empty;
        EnumOptionsText = string.Empty;
        ReservedValuesText = string.Empty;
        RegexPattern = string.Empty;
        MaxLengthText = string.Empty;
        MinValueText = string.Empty;
        MaxValueText = string.Empty;
        _initializing = false;
    }

    public static EditableClaimSchemaRow FromSchema(ClaimFieldSchema schema, Action? onChanged = null)
    {
        var row = new EditableClaimSchemaRow(onChanged);
        row._initializing = true;
        row.Key = schema.Key ?? string.Empty;
        row.Label = schema.Label ?? string.Empty;
        row.Description = schema.Description ?? string.Empty;
        row.SelectedValueType = AllValueTypes.FirstOrDefault(o => o.Value == schema.ValueType) ?? AllValueTypes[0];
        row.IsRequired = schema.IsRequired;
        row.DefaultValue = schema.DefaultValue ?? string.Empty;
        row.EnumOptionsText = schema.EnumOptions != null ? string.Join(", ", schema.EnumOptions) : string.Empty;
        row.ReservedValuesText = schema.ReservedValues != null ? string.Join(", ", schema.ReservedValues) : string.Empty;
        row.RegexPattern = schema.RegexPattern ?? string.Empty;
        row.MaxLengthText = schema.MaxLength?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        row.MinValueText = schema.MinValue?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        row.MaxValueText = schema.MaxValue?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        row._initializing = false;
        return row;
    }

    public ClaimFieldSchema ToSchema()
    {
        return new ClaimFieldSchema
        {
            Key = Key.Trim(),
            Label = Label.Trim(),
            Description = Description.Trim(),
            ValueType = SelectedValueType?.Value ?? ClaimValueType.String,
            IsRequired = IsRequired,
            DefaultValue = DefaultValue.Trim(),
            EnumOptions = SplitCsv(EnumOptionsText),
            ReservedValues = SplitCsv(ReservedValuesText),
            RegexPattern = string.IsNullOrWhiteSpace(RegexPattern) ? null : RegexPattern.Trim(),
            MaxLength = int.TryParse(MaxLengthText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxLen) && maxLen > 0 ? maxLen : null,
            MinValue = long.TryParse(MinValueText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var minVal) ? minVal : null,
            MaxValue = long.TryParse(MaxValueText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxVal) ? maxVal : null,
        };
    }

    public ClaimValueTypeOption[] ValueTypes => AllValueTypes;

    [ObservableProperty]
    public partial string Key { get; set; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEnumType))]
    [NotifyPropertyChangedFor(nameof(IsIntegerType))]
    public partial ClaimValueTypeOption SelectedValueType { get; set; }

    public bool IsEnumType => SelectedValueType?.Value == ClaimValueType.Enum;

    public bool IsIntegerType => SelectedValueType?.Value == ClaimValueType.Integer;

    [ObservableProperty]
    public partial bool IsRequired { get; set; }

    [ObservableProperty]
    public partial string DefaultValue { get; set; }

    [ObservableProperty]
    public partial string EnumOptionsText { get; set; }

    [ObservableProperty]
    public partial string ReservedValuesText { get; set; }

    [ObservableProperty]
    public partial string RegexPattern { get; set; }

    [ObservableProperty]
    public partial string MaxLengthText { get; set; }

    [ObservableProperty]
    public partial string MinValueText { get; set; }

    [ObservableProperty]
    public partial string MaxValueText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdvancedToggleText))]
    public partial bool IsAdvancedExpanded { get; set; }

    public string AdvancedToggleText => IsAdvancedExpanded ? "收起约束 ▲" : "展开约束 ▼";

    partial void OnKeyChanged(string value) => NotifyChanged();
    partial void OnLabelChanged(string value) => NotifyChanged();
    partial void OnDescriptionChanged(string value) => NotifyChanged();
    partial void OnSelectedValueTypeChanged(ClaimValueTypeOption value) => NotifyChanged();
    partial void OnIsRequiredChanged(bool value) => NotifyChanged();
    partial void OnDefaultValueChanged(string value) => NotifyChanged();
    partial void OnEnumOptionsTextChanged(string value) => NotifyChanged();
    partial void OnReservedValuesTextChanged(string value) => NotifyChanged();
    partial void OnRegexPatternChanged(string value) => NotifyChanged();
    partial void OnMaxLengthTextChanged(string value) => NotifyChanged();
    partial void OnMinValueTextChanged(string value) => NotifyChanged();
    partial void OnMaxValueTextChanged(string value) => NotifyChanged();

    private void NotifyChanged()
    {
        if (!_initializing)
        {
            _onChanged?.Invoke();
        }
    }

    [RelayCommand]
    private void ToggleAdvanced() => IsAdvancedExpanded = !IsAdvancedExpanded;

    private static List<string> SplitCsv(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? new List<string>()
            : text.Split([',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
}

public partial class CustomerListItem : ObservableObject
{
    public CustomerListItem(CustomerRecord record, bool isSelected)
    {
        Record = record;
        IsSelected = isSelected;
    }

    public CustomerRecord Record { get; }

    public Guid Id => Record.Id;

    public string Name => Record.Name;

    public string ContactSummary => string.IsNullOrWhiteSpace(Record.Contact)
        ? (string.IsNullOrWhiteSpace(Record.Notes) ? "无联系信息" : Record.Notes)
        : Record.Contact;

    public string ClaimsSummary => Record.DefaultClaims.Count == 0
        ? "无默认参数"
        : string.Join(" · ", Record.DefaultClaims.Take(3).Select(kv => $"{kv.Key}={kv.Value}"))
          + (Record.DefaultClaims.Count > 3 ? $" 等 {Record.DefaultClaims.Count} 项" : string.Empty);

    public bool HasClaims => Record.DefaultClaims.Count > 0;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

public partial class ProductProfileListItem : ObservableObject
{
    public ProductProfileListItem(ProductProfile profile, string boundKeyLabel, bool isSelected)
    {
        Profile = profile;
        BoundKeyLabel = boundKeyLabel;
        IsSelected = isSelected;
    }

    public ProductProfile Profile { get; }

    public Guid Id => Profile.Id;

    public string Name => Profile.Name;

    public string ProductCode => Profile.ProductCode;

    public string BoundKeyLabel { get; }

    public string SchemaSummary
    {
        get
        {
            var scopes = Profile.ScopePresets.Keys
                .Select(s => s switch
                {
                    LicenseScopes.Server => "服务端",
                    LicenseScopes.Device => "设备端",
                    _ => "单机",
                })
                .ToList();
            if (scopes.Count == 0)
            {
                return "未启用场景";
            }

            var fieldCount = Profile.ScopePresets.Values.Sum(p => p.Claims?.Count ?? 0);
            var scopeText = string.Join(" / ", scopes);
            return fieldCount == 0
                ? $"场景：{scopeText}"
                : $"场景：{scopeText} · {fieldCount} 个参数";
        }
    }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

public partial class DirectoryViewModel : ViewModelBase
{
    private readonly ICustomerStore _customerStore;
    private readonly IProductProfileStore _profileStore;
    private readonly IKeyStore _keyStore;
    private readonly IBackupCoordinator _backupCoordinator;
    private readonly IFileService _files;
    private readonly LicenseWorkspace _workspace;

    private List<CustomerRecord> _allCustomers = new();
    private List<ProductProfile> _allProfiles = new();
    private List<KeyRecord> _allKeys = new();

    private Guid? _editingCustomerId;
    private Guid? _editingProfileId;
    private Dictionary<string, ScopePreset> _workingScopePresets = new(StringComparer.OrdinalIgnoreCase);
    private List<ImportMappingPreset> _workingImportMappings = new();
    private bool _loadingEditor;

    public DirectoryViewModel(
        ICustomerStore customerStore,
        IProductProfileStore profileStore,
        IKeyStore keyStore,
        IBackupCoordinator backupCoordinator,
        IFileService files,
        LicenseWorkspace workspace)
    {
        _customerStore = customerStore;
        _profileStore = profileStore;
        _keyStore = keyStore;
        _backupCoordinator = backupCoordinator;
        _files = files;
        _workspace = workspace;

        LicensePolicyOptions =
        [
            new(LicenseTypePolicies.AllowAny, LicenseTypes.Official, "不限（默认正式）"),
            new(LicenseTypePolicies.AllowAny, LicenseTypes.Trial, "不限（默认试用）"),
            new(LicenseTypePolicies.OfficialOnly, LicenseTypes.Official, "仅限正式授权"),
            new(LicenseTypePolicies.TrialOnly, LicenseTypes.Trial, "仅限试用授权"),
        ];

        _loadingEditor = true;
        try
        {
            ActiveTab = "customers";
            CustomerSearchText = string.Empty;
            CustomerName = string.Empty;
            CustomerContact = string.Empty;
            CustomerNotes = string.Empty;

            ProfileName = string.Empty;
            ProfileProductCode = string.Empty;
            ProfileNotes = string.Empty;
            EditingScope = LicenseScopes.Standalone;
            IsStandaloneEnabled = true;
            IsServerEnabled = false;
            IsDeviceEnabled = false;
            EditingScopeLicensePolicyOption = LicensePolicyOptions[0];
            EditingScopeWarnDaysText = "15";
        }
        finally
        {
            _loadingEditor = false;
        }
    }

    public ScopeLicensePolicyOption[] LicensePolicyOptions { get; }

    public ObservableCollection<CustomerListItem> CustomerItems { get; } = new();
    public ObservableCollection<EditableClaimPair> CustomerDefaultClaims { get; } = new();
    public ObservableCollection<KnownClaimKeyItem> KnownClaimItems { get; } = new();

    public ObservableCollection<ProductProfileListItem> ProfileItems { get; } = new();
    public ObservableCollection<KeyPickerOption> AvailableKeys { get; } = new();
    public ObservableCollection<EditableClaimSchemaRow> EditingScopeClaims { get; } = new();
    public ObservableCollection<SavedImportMappingItem> SavedImportMappings { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomersTab))]
    [NotifyPropertyChangedFor(nameof(IsProfilesTab))]
    [NotifyPropertyChangedFor(nameof(HeaderSummaryText))]
    public partial string ActiveTab { get; set; }

    public bool IsCustomersTab => ActiveTab == "customers";
    public bool IsProfilesTab => ActiveTab == "profiles";

    public string HeaderSummaryText => IsCustomersTab
        ? $"共 {_allCustomers.Count} 个客户"
        : $"共 {_allProfiles.Count} 个方案";

    // ----- 客户档案属性 -----

    [ObservableProperty]
    public partial string CustomerSearchText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedCustomer))]
    [NotifyPropertyChangedFor(nameof(CustomerEditorTitle))]
    public partial CustomerListItem? SelectedCustomerItem { get; set; }

    public bool HasSelectedCustomer => SelectedCustomerItem != null;
    public bool HasAnyCustomers => CustomerItems.Count > 0;
    public bool HasKnownClaimItems => KnownClaimItems.Count > 0;

    public string CustomerEditorTitle => _editingCustomerId.HasValue
        ? $"编辑客户：{(string.IsNullOrWhiteSpace(CustomerName) ? "未命名" : CustomerName)}"
        : "新建客户档案";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CustomerEditorTitle))]
    public partial string CustomerName { get; set; }

    [ObservableProperty]
    public partial string CustomerContact { get; set; }

    [ObservableProperty]
    public partial string CustomerNotes { get; set; }

    [ObservableProperty]
    public partial bool IsCustomerDirty { get; set; }

    partial void OnCustomerSearchTextChanged(string value) => ApplyCustomerFilter();

    partial void OnCustomerNameChanged(string value) { if (!_loadingEditor) IsCustomerDirty = true; }
    partial void OnCustomerContactChanged(string value) { if (!_loadingEditor) IsCustomerDirty = true; }
    partial void OnCustomerNotesChanged(string value) { if (!_loadingEditor) IsCustomerDirty = true; }

    // ----- 产品方案属性 -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedProfile))]
    [NotifyPropertyChangedFor(nameof(ProfileEditorTitle))]
    public partial ProductProfileListItem? SelectedProfileItem { get; set; }

    public bool HasSelectedProfile => SelectedProfileItem != null;
    public bool HasAnyProfiles => ProfileItems.Count > 0;
    public bool HasSavedImportMappings => SavedImportMappings.Count > 0;

    public string ProfileEditorTitle => _editingProfileId.HasValue
        ? $"编辑方案：{(string.IsNullOrWhiteSpace(ProfileName) ? "未命名" : ProfileName)}"
        : "新建产品方案";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProfileEditorTitle))]
    public partial string ProfileName { get; set; }

    [ObservableProperty]
    public partial string ProfileProductCode { get; set; }

    [ObservableProperty]
    public partial KeyPickerOption? SelectedDefaultKeyOption { get; set; }

    [ObservableProperty]
    public partial string ProfileNotes { get; set; }

    [ObservableProperty]
    public partial bool IsStandaloneEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsServerEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsDeviceEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingStandaloneScope))]
    [NotifyPropertyChangedFor(nameof(IsEditingServerScope))]
    [NotifyPropertyChangedFor(nameof(IsEditingDeviceScope))]
    [NotifyPropertyChangedFor(nameof(EditingScopeTitleText))]
    public partial string EditingScope { get; set; }

    public bool IsEditingStandaloneScope => string.Equals(EditingScope, LicenseScopes.Standalone, StringComparison.OrdinalIgnoreCase);
    public bool IsEditingServerScope => string.Equals(EditingScope, LicenseScopes.Server, StringComparison.OrdinalIgnoreCase);
    public bool IsEditingDeviceScope => string.Equals(EditingScope, LicenseScopes.Device, StringComparison.OrdinalIgnoreCase);

    public string EditingScopeTitleText => EditingScope switch
    {
        LicenseScopes.Server => "当前配置：C/S 服务端",
        LicenseScopes.Device => "当前配置：C/S 设备端",
        _ => "当前配置：单机软件",
    };

    [ObservableProperty]
    public partial ScopeLicensePolicyOption EditingScopeLicensePolicyOption { get; set; }

    [ObservableProperty]
    public partial string EditingScopeWarnDaysText { get; set; }

    [ObservableProperty]
    public partial bool IsProfileDirty { get; set; }

    partial void OnProfileNameChanged(string value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnProfileProductCodeChanged(string value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnSelectedDefaultKeyOptionChanged(KeyPickerOption? value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnProfileNotesChanged(string value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnEditingScopeLicensePolicyOptionChanged(ScopeLicensePolicyOption value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnEditingScopeWarnDaysTextChanged(string value) { if (!_loadingEditor) IsProfileDirty = true; }

    partial void OnIsStandaloneEnabledChanged(bool value) => HandleScopeToggleChanged(LicenseScopes.Standalone, value);
    partial void OnIsServerEnabledChanged(bool value) => HandleScopeToggleChanged(LicenseScopes.Server, value);
    partial void OnIsDeviceEnabledChanged(bool value) => HandleScopeToggleChanged(LicenseScopes.Device, value);

    public async Task InitializeAsync()
    {
        try
        {
            _allKeys = (await _keyStore.LoadAsync()).ToList();
            _allProfiles = (await _profileStore.LoadAsync()).ToList();
            _allCustomers = (await _customerStore.LoadAsync()).ToList();

            RebuildKnownClaimKeys();
            RebuildProfileItems(_editingProfileId);
            ApplyCustomerFilter();

            if (!IsCustomerDirty)
            {
                if (_editingCustomerId.HasValue)
                {
                    var match = CustomerItems.FirstOrDefault(c => c.Id == _editingCustomerId.Value);
                    if (match != null)
                    {
                        LoadCustomerIntoEditor(match);
                    }
                    else if (CustomerItems.Count > 0)
                    {
                        LoadCustomerIntoEditor(CustomerItems[0]);
                    }
                    else
                    {
                        ResetCustomerEditor(showStatus: false);
                    }
                }
                else if (CustomerItems.Count > 0)
                {
                    LoadCustomerIntoEditor(CustomerItems[0]);
                }
                else
                {
                    ResetCustomerEditor(showStatus: false);
                }
            }

            if (!IsProfileDirty)
            {
                if (_editingProfileId.HasValue)
                {
                    var match = ProfileItems.FirstOrDefault(p => p.Id == _editingProfileId.Value);
                    if (match != null)
                    {
                        LoadProfileIntoEditor(match);
                    }
                    else if (ProfileItems.Count > 0)
                    {
                        LoadProfileIntoEditor(ProfileItems[0]);
                    }
                    else
                    {
                        ResetProfileEditor(showStatus: false);
                    }
                }
                else if (ProfileItems.Count > 0)
                {
                    LoadProfileIntoEditor(ProfileItems[0]);
                }
                else
                {
                    ResetProfileEditor(showStatus: false);
                }
            }
            else
            {
                // 保持正在编辑状态，但仍刷新可选密钥列表和最新保存的表格列映射
                RebuildKeyOptions(SelectedDefaultKeyOption?.KeyId);
            }

            OnPropertyChanged(nameof(HeaderSummaryText));
        }
        catch (Exception ex)
        {
            SetStatus("加载数据失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private void SwitchTab(string? tab)
    {
        if (tab is "customers" or "profiles")
        {
            ActiveTab = tab;
        }
    }

    // ==================== 客户档案命令 ====================

    [RelayCommand]
    private async Task SelectCustomerAsync(CustomerListItem? item)
    {
        if (item == null || (_editingCustomerId == item.Id && !IsCustomerDirty))
        {
            return;
        }

        if (IsCustomerDirty && !await ConfirmDiscardAsync("客户档案"))
        {
            return;
        }

        LoadCustomerIntoEditor(item);
    }

    [RelayCommand]
    private async Task NewCustomerAsync()
    {
        if (IsCustomerDirty && !await ConfirmDiscardAsync("客户档案"))
        {
            return;
        }

        ResetCustomerEditor(showStatus: true);
    }

    [RelayCommand]
    private void AddCustomerClaimRow()
    {
        CustomerDefaultClaims.Add(new EditableClaimPair(onChanged: MarkCustomerDirty));
        IsCustomerDirty = true;
    }

    [RelayCommand]
    private void QuickAddKnownClaimKey(KnownClaimKeyItem? item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.Key))
        {
            return;
        }

        var trimmed = item.Key.Trim();
        if (CustomerDefaultClaims.Any(c => string.Equals(c.Key.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus($"已包含参数「{trimmed}」", StatusKind.Info);
            return;
        }

        CustomerDefaultClaims.Add(new EditableClaimPair(trimmed, string.Empty, MarkCustomerDirty));
        IsCustomerDirty = true;
    }

    [RelayCommand]
    private void RemoveCustomerClaimRow(EditableClaimPair? row)
    {
        if (row != null && CustomerDefaultClaims.Remove(row))
        {
            IsCustomerDirty = true;
        }
    }

    [RelayCommand]
    private async Task SaveCustomerAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var claims = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in CustomerDefaultClaims)
        {
            var k = pair.Key.Trim();
            var v = pair.Value.Trim();
            if (string.IsNullOrEmpty(k) && string.IsNullOrEmpty(v))
            {
                continue;
            }

            if (string.IsNullOrEmpty(k))
            {
                SetStatus($"存在未填写参数名的值「{v}」", StatusKind.Warning);
                return;
            }

            if (claims.ContainsKey(k))
            {
                SetStatus($"参数「{k}」重复定义", StatusKind.Warning);
                return;
            }

            if (!string.IsNullOrEmpty(v))
            {
                claims[k] = v;
            }
        }

        try
        {
            IsBusy = true;
            var now = DateTimeOffset.UtcNow;
            var existing = _editingCustomerId.HasValue
                ? _allCustomers.FirstOrDefault(c => c.Id == _editingCustomerId.Value)
                : null;

            var target = existing ?? new CustomerRecord
            {
                Id = Guid.NewGuid(),
                CreatedAtUtc = now,
            };

            target.Name = CustomerName.Trim();
            target.Contact = CustomerContact.Trim();
            target.Notes = CustomerNotes.Trim();
            target.DefaultClaims = claims;
            target.UpdatedAtUtc = now;
            target.IsDeleted = false;

            var validation = DirectoryValidators.ValidateCustomer(target, _allCustomers, _editingCustomerId);
            if (!validation.IsValid)
            {
                SetStatus(validation.Error ?? "客户信息有误，请核对", StatusKind.Warning);
                return;
            }

            await _customerStore.UpsertAsync(target);
            _workspace.NotifyDataChanged();
            _allCustomers = (await _customerStore.LoadAsync()).ToList();
            ApplyCustomerFilter(target.Id);

            var savedItem = CustomerItems.FirstOrDefault(i => i.Id == target.Id);
            if (savedItem != null)
            {
                LoadCustomerIntoEditor(savedItem);
            }

            OnPropertyChanged(nameof(HeaderSummaryText));
            var msg = $"已保存客户“{target.Name}”";
            SetStatus(msg, StatusKind.Success);
            await TriggerAutoBackupAsync(msg);
        }
        catch (Exception ex)
        {
            SetStatus("保存客户失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteCustomerAsync()
    {
        if (IsBusy || SelectedCustomerItem == null)
        {
            return;
        }

        var id = SelectedCustomerItem.Id;
        var name = SelectedCustomerItem.Name;
        if (!await _files.ConfirmAsync("删除客户", $"确定删除客户“{name}”？\n不影响历史已签发授权。", "删除", "取消"))
        {
            return;
        }

        try
        {
            IsBusy = true;
            await _customerStore.DeleteAsync(id);
            if (_workspace.ActiveCustomerId == id)
            {
                _workspace.ActiveCustomerId = null;
            }

            _workspace.NotifyDataChanged();
            _allCustomers = (await _customerStore.LoadAsync()).ToList();
            ApplyCustomerFilter();
            if (CustomerItems.Count > 0)
            {
                LoadCustomerIntoEditor(CustomerItems[0]);
            }
            else
            {
                ResetCustomerEditor(showStatus: false);
            }

            OnPropertyChanged(nameof(HeaderSummaryText));
            var msg = $"已删除客户“{name}”";
            SetStatus(msg, StatusKind.Success);
            await TriggerAutoBackupAsync(msg);
        }
        catch (Exception ex)
        {
            SetStatus("删除客户失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task UseSelectedCustomerForIssuanceAsync()
        => SelectedCustomerItem != null ? UseCustomerItemForIssuanceAsync(SelectedCustomerItem) : Task.CompletedTask;

    [RelayCommand]
    private async Task UseCustomerItemForIssuanceAsync(CustomerListItem? item)
    {
        if (item == null)
        {
            return;
        }

        _workspace.PendingSelectCustomerId = item.Id;
        await AppShell.NavigateToSectionAsync("license");
    }

    [RelayCommand]
    private Task ViewSelectedCustomerLedgerAsync()
        => SelectedCustomerItem != null ? ViewCustomerItemLedgerAsync(SelectedCustomerItem) : Task.CompletedTask;

    [RelayCommand]
    private async Task ViewCustomerItemLedgerAsync(CustomerListItem? item)
    {
        if (item == null)
        {
            return;
        }

        _workspace.PendingLedgerFilterCustomerName = item.Name;
        await AppShell.NavigateToSectionAsync("ledger");
    }

    // ==================== 产品方案命令 ====================

    [RelayCommand]
    private async Task SelectProfileAsync(ProductProfileListItem? item)
    {
        if (item == null || (_editingProfileId == item.Id && !IsProfileDirty))
        {
            return;
        }

        if (IsProfileDirty && !await ConfirmDiscardAsync("产品方案"))
        {
            return;
        }

        LoadProfileIntoEditor(item);
    }

    [RelayCommand]
    private async Task NewProfileAsync()
    {
        if (IsProfileDirty && !await ConfirmDiscardAsync("产品方案"))
        {
            return;
        }

        ResetProfileEditor(showStatus: true);
    }

    [RelayCommand]
    private void SelectEditingScope(string? scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
        {
            return;
        }

        if (string.Equals(EditingScope, scope, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // 先校验并保存当前正在编辑的已启用场景，失败则阻止切换避免静默丢数据
        if (IsScopeEnabled(EditingScope) && !TryFlushCurrentScopeToWorkingMap(out var err))
        {
            SetStatus(err ?? "当前场景配置有误，请先修正", StatusKind.Warning);
            return;
        }

        // 点选未启用的场景时自动启用并切过去
        if (!IsScopeEnabled(scope))
        {
            SetScopeEnabledFlag(scope, true);
            if (!_workingScopePresets.ContainsKey(scope))
            {
                _workingScopePresets[scope] = CreateDefaultScopePreset();
            }

            IsProfileDirty = true;
        }

        EditingScope = scope;
        LoadScopeFromWorkingMap(scope);
    }

    [RelayCommand]
    private void AddSchemaField()
    {
        EditingScopeClaims.Add(new EditableClaimSchemaRow(MarkProfileDirty));
        IsProfileDirty = true;
    }

    [RelayCommand]
    private void AddSampleIntegerField()
    {
        if (!TryEnsureUniqueSampleKey("maxDevices"))
        {
            return;
        }

        var row = EditableClaimSchemaRow.FromSchema(new ClaimFieldSchema
        {
            Key = "maxDevices",
            Label = "最大设备数",
            Description = "0 或留空表示不限制",
            ValueType = ClaimValueType.Integer,
            DefaultValue = "0",
            MinValue = 0,
        }, MarkProfileDirty);
        EditingScopeClaims.Add(row);
        IsProfileDirty = true;
    }

    [RelayCommand]
    private void AddSampleDeviceModelField()
    {
        if (!TryEnsureUniqueSampleKey("deviceModel"))
        {
            return;
        }

        var row = EditableClaimSchemaRow.FromSchema(new ClaimFieldSchema
        {
            Key = "deviceModel",
            Label = "设备型号",
            Description = "设备硬件型号标识",
            ValueType = ClaimValueType.String,
            MaxLength = 64,
        }, MarkProfileDirty);
        EditingScopeClaims.Add(row);
        IsProfileDirty = true;
    }

    [RelayCommand]
    private void AddSampleEditionField()
    {
        if (!TryEnsureUniqueSampleKey("edition"))
        {
            return;
        }

        var row = EditableClaimSchemaRow.FromSchema(new ClaimFieldSchema
        {
            Key = "edition",
            Label = "授权版本",
            Description = "如标准版、专业版",
            ValueType = ClaimValueType.Enum,
            EnumOptions = ["standard", "pro", "enterprise"],
        }, MarkProfileDirty);
        EditingScopeClaims.Add(row);
        IsProfileDirty = true;
    }

    [RelayCommand]
    private void AddSampleSlugField()
    {
        if (!TryEnsureUniqueSampleKey("oemCode"))
        {
            return;
        }

        var row = EditableClaimSchemaRow.FromSchema(new ClaimFieldSchema
        {
            Key = "oemCode",
            Label = "渠道标识",
            Description = "小写字母、数字及 -_. 组合",
            ValueType = ClaimValueType.Slug,
            MaxLength = 64,
            ReservedValues = ["universal", "default"],
        }, MarkProfileDirty);
        EditingScopeClaims.Add(row);
        IsProfileDirty = true;
    }

    [RelayCommand]
    private void RemoveSchemaField(EditableClaimSchemaRow? row)
    {
        if (row != null && EditingScopeClaims.Remove(row))
        {
            IsProfileDirty = true;
        }
    }

    [RelayCommand]
    private void RemoveSavedImportMapping(SavedImportMappingItem? item)
    {
        if (item == null)
        {
            return;
        }

        _workingImportMappings.Remove(item.Preset);
        SavedImportMappings.Remove(item);
        OnPropertyChanged(nameof(HasSavedImportMappings));
        IsProfileDirty = true;
    }

    [RelayCommand]
    private async Task SaveProfileAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!IsStandaloneEnabled && !IsServerEnabled && !IsDeviceEnabled)
        {
            SetStatus("请至少启用一个适用场景", StatusKind.Warning);
            return;
        }

        if (IsScopeEnabled(EditingScope) && !TryFlushCurrentScopeToWorkingMap(out var scopeErr))
        {
            SetStatus(scopeErr ?? "当前场景配置有误", StatusKind.Warning);
            return;
        }

        // 只保留已启用的场景，彻底清除未启用空壳
        var enabledPresets = new Dictionary<string, ScopePreset>(StringComparer.OrdinalIgnoreCase);
        foreach (var scope in new[] { LicenseScopes.Standalone, LicenseScopes.Server, LicenseScopes.Device })
        {
            if (!IsScopeEnabled(scope))
            {
                continue;
            }

            enabledPresets[scope] = _workingScopePresets.TryGetValue(scope, out var existingPreset)
                ? existingPreset
                : CreateDefaultScopePreset();
        }

        if (SelectedDefaultKeyOption is { IsMissing: true })
        {
            SetStatus("原绑定密钥已删除，请重选默认密钥", StatusKind.Warning);
            return;
        }

        try
        {
            IsBusy = true;
            // 读库校验最新版本，避免覆盖签发页刚保存的表格列映射
            _allProfiles = (await _profileStore.LoadAsync()).ToList();

            var now = DateTimeOffset.UtcNow;
            var existing = _editingProfileId.HasValue
                ? _allProfiles.FirstOrDefault(p => p.Id == _editingProfileId.Value)
                : null;

            var target = existing ?? new ProductProfile
            {
                Id = Guid.NewGuid(),
                CreatedAtUtc = now,
            };

            target.Name = ProfileName.Trim();
            target.ProductCode = ProfileProductCode.Trim();
            target.DefaultKeyId = SelectedDefaultKeyOption?.KeyId;
            target.Notes = ProfileNotes.Trim();
            target.ScopePresets = CloneScopePresets(enabledPresets);
            target.ImportMappings = _workingImportMappings.ToList();
            target.UpdatedAtUtc = now;
            target.IsDeleted = false;

            var validation = DirectoryValidators.ValidateProductProfile(
                target,
                _allProfiles,
                _editingProfileId,
                requireAtLeastOneScope: true);
            if (!validation.IsValid)
            {
                SetStatus(validation.Error ?? "方案信息有误，请核对", StatusKind.Warning);
                return;
            }

            await _profileStore.UpsertAsync(target);
            _workspace.NotifyDataChanged();
            _allProfiles = (await _profileStore.LoadAsync()).ToList();
            RebuildKnownClaimKeys();
            RebuildProfileItems(target.Id);

            var savedItem = ProfileItems.FirstOrDefault(i => i.Id == target.Id);
            if (savedItem != null)
            {
                LoadProfileIntoEditor(savedItem);
            }

            OnPropertyChanged(nameof(HeaderSummaryText));
            var msg = $"已保存方案“{target.Name}”";
            SetStatus(msg, StatusKind.Success);
            await TriggerAutoBackupAsync(msg);
        }
        catch (Exception ex)
        {
            SetStatus("保存方案失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteProfileAsync()
    {
        if (IsBusy || SelectedProfileItem == null)
        {
            return;
        }

        var id = SelectedProfileItem.Id;
        var name = SelectedProfileItem.Name;
        if (!await _files.ConfirmAsync("删除产品方案", $"确定删除产品方案“{name}”？", "删除", "取消"))
        {
            return;
        }

        try
        {
            IsBusy = true;
            await _profileStore.DeleteAsync(id);
            if (_workspace.ActiveProductProfileId == id)
            {
                _workspace.ActiveProductProfileId = null;
            }

            _workspace.NotifyDataChanged();
            _allProfiles = (await _profileStore.LoadAsync()).ToList();
            RebuildKnownClaimKeys();
            RebuildProfileItems(null);
            if (ProfileItems.Count > 0)
            {
                LoadProfileIntoEditor(ProfileItems[0]);
            }
            else
            {
                ResetProfileEditor(showStatus: false);
            }

            OnPropertyChanged(nameof(HeaderSummaryText));
            var msg = $"已删除方案“{name}”";
            SetStatus(msg, StatusKind.Success);
            await TriggerAutoBackupAsync(msg);
        }
        catch (Exception ex)
        {
            SetStatus("删除方案失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task ExportSelectedProfileJsonAsync()
        => SelectedProfileItem != null ? ExportProfileItemJsonAsync(SelectedProfileItem) : Task.CompletedTask;

    [RelayCommand]
    private async Task ExportProfileItemJsonAsync(ProductProfileListItem? item)
    {
        if (item == null)
        {
            return;
        }

        try
        {
            var json = DirectoryValidators.ExportProductProfileJson(item.Profile, _allKeys);
            var safeFileName = SanitizeFileName($"{item.Profile.ProductCode}-profile.json");
            await _files.CopyTextAsync(json);
            var saved = await _files.SaveTextFileAsync(safeFileName, json, "产品方案", ".json");
            SetStatus(
                saved != null
                    ? $"已导出方案“{item.Name}”"
                    : $"已复制方案“{item.Name}”",
                StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("导出方案失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task ImportProfileJsonAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            var json = await _files.PickTextFileAsync("选择产品方案文件");
            if (json == null)
            {
                return;
            }

            var result = DirectoryValidators.ImportProductProfileJson(json, _allProfiles, _allKeys);
            if (!result.Success || result.Profile == null)
            {
                SetStatus(result.Error ?? "方案文件无效，请重新选择", StatusKind.Error);
                return;
            }

            IsBusy = true;
            await _profileStore.UpsertAsync(result.Profile);
            _workspace.NotifyDataChanged();
            _allProfiles = (await _profileStore.LoadAsync()).ToList();
            RebuildKnownClaimKeys();
            RebuildProfileItems(result.Profile.Id);
            ActiveTab = "profiles";

            var importedItem = ProfileItems.FirstOrDefault(p => p.Id == result.Profile.Id);
            if (importedItem != null)
            {
                LoadProfileIntoEditor(importedItem);
            }

            OnPropertyChanged(nameof(HeaderSummaryText));
            var keyHint = string.IsNullOrEmpty(result.MatchedKeyName)
                ? "，请手动绑定默认密钥"
                : $"，已关联密钥“{result.MatchedKeyName}”";
            SetStatus($"已导入方案“{result.Profile.Name}”{keyHint}", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("导入方案失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task UseSelectedProfileForIssuanceAsync()
        => SelectedProfileItem != null ? UseProfileItemForIssuanceAsync(SelectedProfileItem) : Task.CompletedTask;

    [RelayCommand]
    private async Task UseProfileItemForIssuanceAsync(ProductProfileListItem? item)
    {
        if (item == null)
        {
            return;
        }

        _workspace.PendingSelectProductProfileId = item.Id;
        await AppShell.NavigateToSectionAsync("license");
    }

    // ==================== 内部辅助 ====================

    private void MarkCustomerDirty()
    {
        if (!_loadingEditor)
        {
            IsCustomerDirty = true;
        }
    }

    private void MarkProfileDirty()
    {
        if (!_loadingEditor)
        {
            IsProfileDirty = true;
        }
    }

    private bool TryEnsureUniqueSampleKey(string key)
    {
        if (EditingScopeClaims.Any(c => string.Equals(c.Key.Trim(), key, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus($"当前场景已包含参数「{key}」", StatusKind.Info);
            return false;
        }

        return true;
    }

    private void HandleScopeToggleChanged(string scope, bool enabled)
    {
        if (_loadingEditor)
        {
            return;
        }

        if (enabled)
        {
            if (!_workingScopePresets.ContainsKey(scope))
            {
                _workingScopePresets[scope] = CreateDefaultScopePreset();
            }

            // 开启后直接切过去方便立即配置
            if (!string.Equals(EditingScope, scope, StringComparison.OrdinalIgnoreCase))
            {
                if (IsScopeEnabled(EditingScope))
                {
                    TryFlushCurrentScopeToWorkingMap(out _);
                }

                EditingScope = scope;
                LoadScopeFromWorkingMap(scope);
            }

            IsProfileDirty = true;
            return;
        }

        // 不允许关闭最后一个已启用场景
        if (!IsStandaloneEnabled && !IsServerEnabled && !IsDeviceEnabled)
        {
            _loadingEditor = true;
            try
            {
                SetScopeEnabledFlag(scope, true);
            }
            finally
            {
                _loadingEditor = false;
            }

            SetStatus("至少保留一个适用场景", StatusKind.Warning);
            return;
        }

        _workingScopePresets.Remove(scope);
        IsProfileDirty = true;

        if (string.Equals(EditingScope, scope, StringComparison.OrdinalIgnoreCase))
        {
            var next = GetFirstEnabledScope();
            EditingScope = next;
            LoadScopeFromWorkingMap(next);
        }
    }

    private bool IsScopeEnabled(string scope) => scope switch
    {
        LicenseScopes.Server => IsServerEnabled,
        LicenseScopes.Device => IsDeviceEnabled,
        _ => IsStandaloneEnabled,
    };

    private void SetScopeEnabledFlag(string scope, bool value)
    {
        switch (scope)
        {
            case LicenseScopes.Server:
                IsServerEnabled = value;
                break;
            case LicenseScopes.Device:
                IsDeviceEnabled = value;
                break;
            default:
                IsStandaloneEnabled = value;
                break;
        }
    }

    private string GetFirstEnabledScope()
    {
        if (IsStandaloneEnabled) return LicenseScopes.Standalone;
        if (IsServerEnabled) return LicenseScopes.Server;
        if (IsDeviceEnabled) return LicenseScopes.Device;
        return LicenseScopes.Standalone;
    }

    private static ScopePreset CreateDefaultScopePreset() => new()
    {
        DefaultLicenseType = LicenseTypes.Official,
        LicenseTypePolicy = LicenseTypePolicies.AllowAny,
        DefaultWarnDays = 15,
        Claims = new List<ClaimFieldSchema>(),
    };

    private void ApplyCustomerFilter(Guid? keepSelectedId = null)
    {
        var query = (CustomerSearchText ?? string.Empty).Trim();
        var selectedId = keepSelectedId ?? _editingCustomerId;
        CustomerItems.Clear();

        foreach (var c in _allCustomers)
        {
            if (!string.IsNullOrEmpty(query)
                && !c.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !c.Contact.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !c.Notes.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !c.DefaultClaims.Any(kv => kv.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || kv.Value.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            CustomerItems.Add(new CustomerListItem(c, selectedId.HasValue && c.Id == selectedId.Value));
        }

        OnPropertyChanged(nameof(HasAnyCustomers));
    }

    private void RebuildProfileItems(Guid? selectedId)
    {
        ProfileItems.Clear();
        foreach (var p in _allProfiles)
        {
            var keyLabel = "未绑定默认密钥";
            if (p.DefaultKeyId.HasValue)
            {
                var k = _allKeys.FirstOrDefault(x => x.Id == p.DefaultKeyId.Value);
                keyLabel = k != null ? $"默认密钥：{k.Name}" : "⚠ 原绑定密钥已删除";
            }

            ProfileItems.Add(new ProductProfileListItem(p, keyLabel, selectedId.HasValue && p.Id == selectedId.Value));
        }

        OnPropertyChanged(nameof(HasAnyProfiles));
    }

    private void RebuildKeyOptions(Guid? targetKeyId)
    {
        AvailableKeys.Clear();
        AvailableKeys.Add(new KeyPickerOption(null, "不绑定默认密钥"));
        foreach (var k in _allKeys)
        {
            var suffix = string.IsNullOrEmpty(k.PublicKeyFingerprint) ? string.Empty : $" · {k.PublicKeyFingerprint}";
            AvailableKeys.Add(new KeyPickerOption(k.Id, k.Name + suffix));
        }

        if (targetKeyId.HasValue && AvailableKeys.All(o => o.KeyId != targetKeyId.Value))
        {
            var missingOpt = new KeyPickerOption(targetKeyId.Value, "⚠ 原绑定密钥已删除（请重选）", IsMissing: true);
            AvailableKeys.Add(missingOpt);
            SelectedDefaultKeyOption = missingOpt;
            return;
        }

        SelectedDefaultKeyOption = AvailableKeys.FirstOrDefault(o => o.KeyId == targetKeyId) ?? AvailableKeys[0];
    }

    private void RebuildKnownClaimKeys()
    {
        var keySources = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _allProfiles)
        {
            foreach (var (scope, preset) in p.ScopePresets)
            {
                var scopeLabel = scope switch
                {
                    LicenseScopes.Server => "服务端",
                    LicenseScopes.Device => "设备端",
                    _ => "单机",
                };
                var sourceTag = $"{p.Name}/{scopeLabel}";

                foreach (var field in preset.Claims ?? Enumerable.Empty<ClaimFieldSchema>())
                {
                    if (string.IsNullOrWhiteSpace(field.Key))
                    {
                        continue;
                    }

                    var key = field.Key.Trim();
                    if (!keySources.TryGetValue(key, out var list))
                    {
                        list = new List<string>();
                        keySources[key] = list;
                    }

                    if (!list.Contains(sourceTag, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(sourceTag);
                    }
                }
            }
        }

        KnownClaimItems.Clear();
        foreach (var kv in keySources.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var sourceDesc = kv.Value.Count <= 2
                ? string.Join("、", kv.Value)
                : $"{kv.Value[0]} 等 {kv.Value.Count} 处";
            KnownClaimItems.Add(new KnownClaimKeyItem(kv.Key, $"+ {kv.Key} ({sourceDesc})"));
        }

        OnPropertyChanged(nameof(HasKnownClaimItems));
    }

    private void LoadCustomerIntoEditor(CustomerListItem item)
    {
        _loadingEditor = true;
        try
        {
            _editingCustomerId = item.Id;
            SelectedCustomerItem = item;
            foreach (var x in CustomerItems) x.IsSelected = x.Id == item.Id;

            CustomerName = item.Record.Name;
            CustomerContact = item.Record.Contact;
            CustomerNotes = item.Record.Notes;

            CustomerDefaultClaims.Clear();
            foreach (var kv in item.Record.DefaultClaims)
            {
                CustomerDefaultClaims.Add(new EditableClaimPair(kv.Key, kv.Value, MarkCustomerDirty));
            }

            IsCustomerDirty = false;
        }
        finally
        {
            _loadingEditor = false;
        }

        OnPropertyChanged(nameof(CustomerEditorTitle));
    }

    private void ResetCustomerEditor(bool showStatus)
    {
        _loadingEditor = true;
        try
        {
            _editingCustomerId = null;
            SelectedCustomerItem = null;
            foreach (var x in CustomerItems) x.IsSelected = false;

            CustomerName = string.Empty;
            CustomerContact = string.Empty;
            CustomerNotes = string.Empty;
            CustomerDefaultClaims.Clear();
            IsCustomerDirty = false;
        }
        finally
        {
            _loadingEditor = false;
        }

        OnPropertyChanged(nameof(CustomerEditorTitle));
        if (showStatus)
        {
            SetStatus("请填写新客户信息", StatusKind.Info);
        }
    }

    private void LoadProfileIntoEditor(ProductProfileListItem item)
    {
        _loadingEditor = true;
        try
        {
            _editingProfileId = item.Id;
            SelectedProfileItem = item;
            foreach (var x in ProfileItems) x.IsSelected = x.Id == item.Id;

            ProfileName = item.Profile.Name;
            ProfileProductCode = item.Profile.ProductCode;
            ProfileNotes = item.Profile.Notes;
            RebuildKeyOptions(item.Profile.DefaultKeyId);

            _workingScopePresets = CloneScopePresets(item.Profile.ScopePresets);
            _workingImportMappings = item.Profile.ImportMappings?.ToList() ?? new();
            RebuildSavedImportMappings();

            IsStandaloneEnabled = _workingScopePresets.ContainsKey(LicenseScopes.Standalone);
            IsServerEnabled = _workingScopePresets.ContainsKey(LicenseScopes.Server);
            IsDeviceEnabled = _workingScopePresets.ContainsKey(LicenseScopes.Device);

            // 兼容极端旧数据（零场景时兜底启用单机）
            if (!IsStandaloneEnabled && !IsServerEnabled && !IsDeviceEnabled)
            {
                IsStandaloneEnabled = true;
                _workingScopePresets[LicenseScopes.Standalone] = CreateDefaultScopePreset();
            }

            // 优先定位到有参数字段的首个已启用场景，避免落入空页
            var preferredScope = _workingScopePresets
                .FirstOrDefault(kv => (kv.Value.Claims?.Count ?? 0) > 0).Key
                ?? GetFirstEnabledScope();
            EditingScope = preferredScope;
            LoadScopeFromWorkingMap(preferredScope);

            IsProfileDirty = false;
        }
        finally
        {
            _loadingEditor = false;
        }

        OnPropertyChanged(nameof(ProfileEditorTitle));
    }

    private void ResetProfileEditor(bool showStatus)
    {
        _loadingEditor = true;
        try
        {
            _editingProfileId = null;
            SelectedProfileItem = null;
            foreach (var x in ProfileItems) x.IsSelected = false;

            ProfileName = string.Empty;
            ProfileProductCode = string.Empty;
            ProfileNotes = string.Empty;
            RebuildKeyOptions(null);

            _workingScopePresets = new Dictionary<string, ScopePreset>(StringComparer.OrdinalIgnoreCase)
            {
                [LicenseScopes.Standalone] = CreateDefaultScopePreset()
            };
            _workingImportMappings = new();
            RebuildSavedImportMappings();

            IsStandaloneEnabled = true;
            IsServerEnabled = false;
            IsDeviceEnabled = false;
            EditingScope = LicenseScopes.Standalone;
            LoadScopeFromWorkingMap(EditingScope);

            IsProfileDirty = false;
        }
        finally
        {
            _loadingEditor = false;
        }

        OnPropertyChanged(nameof(ProfileEditorTitle));
        if (showStatus)
        {
            SetStatus("请填写新方案信息", StatusKind.Info);
        }
    }

    private void RebuildSavedImportMappings()
    {
        SavedImportMappings.Clear();
        foreach (var m in _workingImportMappings)
        {
            SavedImportMappings.Add(new SavedImportMappingItem(m));
        }

        OnPropertyChanged(nameof(HasSavedImportMappings));
    }

    private void LoadScopeFromWorkingMap(string scope)
    {
        var prevLoading = _loadingEditor;
        _loadingEditor = true;
        try
        {
            _workingScopePresets.TryGetValue(scope, out var preset);
            var policy = preset?.LicenseTypePolicy ?? LicenseTypePolicies.AllowAny;
            var defType = preset?.GetEffectiveDefaultLicenseType() ?? LicenseTypes.Official;

            EditingScopeLicensePolicyOption = LicensePolicyOptions.FirstOrDefault(o =>
                string.Equals(o.Policy, policy, StringComparison.OrdinalIgnoreCase)
                && string.Equals(o.DefaultLicenseType, defType, StringComparison.OrdinalIgnoreCase))
                ?? LicensePolicyOptions.FirstOrDefault(o => string.Equals(o.Policy, policy, StringComparison.OrdinalIgnoreCase))
                ?? LicensePolicyOptions[0];

            EditingScopeWarnDaysText = (preset?.DefaultWarnDays ?? 15).ToString(CultureInfo.InvariantCulture);

            EditingScopeClaims.Clear();
            if (preset?.Claims != null)
            {
                foreach (var schema in preset.Claims)
                {
                    EditingScopeClaims.Add(EditableClaimSchemaRow.FromSchema(schema, MarkProfileDirty));
                }
            }
        }
        finally
        {
            _loadingEditor = prevLoading;
        }
    }

    private bool TryFlushCurrentScopeToWorkingMap(out string? error)
    {
        error = null;
        if (!int.TryParse(EditingScopeWarnDaysText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var warnDays)
            || warnDays < 0 || warnDays > 3650)
        {
            error = "预警天数需为 0–3650 之间的整数";
            return false;
        }

        var fields = new List<ClaimFieldSchema>();
        foreach (var row in EditingScopeClaims)
        {
            if (string.IsNullOrWhiteSpace(row.Key) && string.IsNullOrWhiteSpace(row.Label))
            {
                continue;
            }

            fields.Add(row.ToSchema());
        }

        var policyOpt = EditingScopeLicensePolicyOption ?? LicensePolicyOptions[0];
        _workingScopePresets[EditingScope] = new ScopePreset
        {
            DefaultLicenseType = policyOpt.DefaultLicenseType,
            LicenseTypePolicy = policyOpt.Policy,
            DefaultWarnDays = warnDays,
            Claims = fields
        };
        return true;
    }

    private static Dictionary<string, ScopePreset> CloneScopePresets(Dictionary<string, ScopePreset>? source)
    {
        var copy = new Dictionary<string, ScopePreset>(StringComparer.OrdinalIgnoreCase);
        if (source == null)
        {
            return copy;
        }

        foreach (var (scope, preset) in source)
        {
            if (preset == null) continue;
            copy[scope] = new ScopePreset
            {
                DefaultLicenseType = preset.DefaultLicenseType,
                LicenseTypePolicy = preset.LicenseTypePolicy,
                DefaultWarnDays = preset.DefaultWarnDays,
                Claims = preset.Claims?.Select(c => new ClaimFieldSchema
                {
                    Key = c.Key,
                    Label = c.Label,
                    Description = c.Description,
                    ValueType = c.ValueType,
                    IsRequired = c.IsRequired,
                    DefaultValue = c.DefaultValue,
                    EnumOptions = c.EnumOptions?.ToList() ?? new(),
                    RegexPattern = c.RegexPattern,
                    MinValue = c.MinValue,
                    MaxValue = c.MaxValue,
                    MaxLength = c.MaxLength,
                    ReservedValues = c.ReservedValues?.ToList() ?? new()
                }).ToList() ?? new()
            };
        }

        return copy;
    }

    private Task<bool> ConfirmDiscardAsync(string targetName)
        => _files.ConfirmAsync(
            "未保存的更改",
            $"当前{targetName}有未保存修改，是否放弃？",
            "放弃修改",
            "继续编辑");

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars);
    }

    private async Task TriggerAutoBackupAsync(string baseMsg)
    {
        var res = await _backupCoordinator.AutoBackupIfEnabledAsync();
        if (res is { Success: false })
        {
            SetStatus($"{baseMsg}，但自动备份失败：{res.Message}", StatusKind.Warning, autoDismiss: false);
        }
    }
}
