using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed record KeyPickerOption(Guid? KeyId, string DisplayName);

public sealed record ClaimValueTypeOption(ClaimValueType Value, string Label);

public partial class EditableClaimPair : ObservableObject
{
    public EditableClaimPair(string key = "", string value = "")
    {
        Key = key;
        Value = value;
    }

    [ObservableProperty]
    public partial string Key { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; }
}

public partial class EditableClaimSchemaRow : ObservableObject
{
    public static ClaimValueTypeOption[] AllValueTypes { get; } =
    [
        new(ClaimValueType.String, "文本 (String)"),
        new(ClaimValueType.Integer, "整数 (Integer)"),
        new(ClaimValueType.Slug, "小写标识 (Slug)"),
        new(ClaimValueType.Enum, "枚举 (Enum)"),
        new(ClaimValueType.Boolean, "布尔 (Boolean)"),
    ];

    public EditableClaimSchemaRow()
    {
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
    }

    public static EditableClaimSchemaRow FromSchema(ClaimFieldSchema schema)
    {
        var row = new EditableClaimSchemaRow
        {
            Key = schema.Key ?? string.Empty,
            Label = schema.Label ?? string.Empty,
            Description = schema.Description ?? string.Empty,
            SelectedValueType = AllValueTypes.FirstOrDefault(o => o.Value == schema.ValueType) ?? AllValueTypes[0],
            IsRequired = schema.IsRequired,
            DefaultValue = schema.DefaultValue ?? string.Empty,
            EnumOptionsText = schema.EnumOptions != null ? string.Join(", ", schema.EnumOptions) : string.Empty,
            ReservedValuesText = schema.ReservedValues != null ? string.Join(", ", schema.ReservedValues) : string.Empty,
            RegexPattern = schema.RegexPattern ?? string.Empty,
            MaxLengthText = schema.MaxLength?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            MinValueText = schema.MinValue?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            MaxValueText = schema.MaxValue?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        };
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
        ? "未配置默认 Claims"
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
            var fieldCount = Profile.ScopePresets.Values.Sum(p => p.Claims?.Count ?? 0);
            var scopeCount = Profile.ScopePresets.Count(kv => (kv.Value.Claims?.Count ?? 0) > 0);
            return fieldCount == 0
                ? "未定义 Claims 字段"
                : $"{scopeCount} 个作用域 · 共 {fieldCount} 个 Claim 字段";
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

        LicenseTypeOptions =
        [
            new(LicenseTypes.Official, "正式授权"),
            new(LicenseTypes.Trial, "试用授权"),
        ];

        ActiveTab = "customers";
        CustomerSearchText = string.Empty;
        CustomerName = string.Empty;
        CustomerContact = string.Empty;
        CustomerNotes = string.Empty;

        ProfileName = string.Empty;
        ProfileProductCode = string.Empty;
        ProfileNotes = string.Empty;
        EditingScope = LicenseScopes.Device;
        EditingScopeLicenseTypeOption = LicenseTypeOptions[0];
        EditingScopeWarnDaysText = "15";
    }

    public NamedOption[] LicenseTypeOptions { get; }

    public ObservableCollection<CustomerListItem> CustomerItems { get; } = new();
    public ObservableCollection<EditableClaimPair> CustomerDefaultClaims { get; } = new();
    public ObservableCollection<string> KnownClaimKeys { get; } = new();

    public ObservableCollection<ProductProfileListItem> ProfileItems { get; } = new();
    public ObservableCollection<KeyPickerOption> AvailableKeys { get; } = new();
    public ObservableCollection<EditableClaimSchemaRow> EditingScopeClaims { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomersTab))]
    [NotifyPropertyChangedFor(nameof(IsProfilesTab))]
    [NotifyPropertyChangedFor(nameof(HeaderSummaryText))]
    public partial string ActiveTab { get; set; }

    public bool IsCustomersTab => ActiveTab == "customers";
    public bool IsProfilesTab => ActiveTab == "profiles";

    public string HeaderSummaryText => IsCustomersTab
        ? $"共 {_allCustomers.Count} 个客户档案 · 维护客户默认 Claims（如 OEM 渠道标识）"
        : $"共 {_allProfiles.Count} 个产品方案 · 绑定产品标识、默认密钥与各 Scope Claims 规范";

    // ----- 客户档案属性 -----

    [ObservableProperty]
    public partial string CustomerSearchText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedCustomer))]
    [NotifyPropertyChangedFor(nameof(CustomerEditorTitle))]
    public partial CustomerListItem? SelectedCustomerItem { get; set; }

    public bool HasSelectedCustomer => SelectedCustomerItem != null;
    public bool HasAnyCustomers => CustomerItems.Count > 0;
    public bool HasKnownClaimKeys => KnownClaimKeys.Count > 0;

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
    [NotifyPropertyChangedFor(nameof(IsEditingStandaloneScope))]
    [NotifyPropertyChangedFor(nameof(IsEditingServerScope))]
    [NotifyPropertyChangedFor(nameof(IsEditingDeviceScope))]
    public partial string EditingScope { get; set; }

    public bool IsEditingStandaloneScope => string.Equals(EditingScope, LicenseScopes.Standalone, StringComparison.OrdinalIgnoreCase);
    public bool IsEditingServerScope => string.Equals(EditingScope, LicenseScopes.Server, StringComparison.OrdinalIgnoreCase);
    public bool IsEditingDeviceScope => string.Equals(EditingScope, LicenseScopes.Device, StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    public partial NamedOption EditingScopeLicenseTypeOption { get; set; }

    [ObservableProperty]
    public partial string EditingScopeWarnDaysText { get; set; }

    [ObservableProperty]
    public partial bool IsProfileDirty { get; set; }

    partial void OnProfileNameChanged(string value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnProfileProductCodeChanged(string value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnSelectedDefaultKeyOptionChanged(KeyPickerOption? value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnProfileNotesChanged(string value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnEditingScopeLicenseTypeOptionChanged(NamedOption value) { if (!_loadingEditor) IsProfileDirty = true; }
    partial void OnEditingScopeWarnDaysTextChanged(string value) { if (!_loadingEditor) IsProfileDirty = true; }

    public async Task InitializeAsync()
    {
        try
        {
            _allKeys = (await _keyStore.LoadAsync()).ToList();
            _allProfiles = (await _profileStore.LoadAsync()).ToList();
            _allCustomers = (await _customerStore.LoadAsync()).ToList();

            RebuildKeyOptions();
            RebuildKnownClaimKeys();
            RebuildProfileItems(_editingProfileId);
            ApplyCustomerFilter();

            if (!IsCustomerDirty)
            {
                if (_editingCustomerId.HasValue)
                {
                    var match = CustomerItems.FirstOrDefault(c => c.Id == _editingCustomerId.Value);
                    if (match != null) LoadCustomerIntoEditor(match);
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
                    if (match != null) LoadProfileIntoEditor(match);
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

            OnPropertyChanged(nameof(HeaderSummaryText));
        }
        catch (Exception ex)
        {
            SetStatus("加载客户与方案数据失败：" + ex.Message, StatusKind.Error);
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
        CustomerDefaultClaims.Add(new EditableClaimPair());
        IsCustomerDirty = true;
    }

    [RelayCommand]
    private void QuickAddKnownClaimKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        var trimmed = key.Trim();
        if (CustomerDefaultClaims.Any(c => string.Equals(c.Key.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus($"当前客户已包含默认 Claim「{trimmed}」。", StatusKind.Info);
            return;
        }

        CustomerDefaultClaims.Add(new EditableClaimPair(trimmed, string.Empty));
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
                SetStatus($"客户默认 Claims 中存在缺少键名的值「{v}」。", StatusKind.Warning);
                return;
            }

            if (claims.ContainsKey(k))
            {
                SetStatus($"客户默认 Claims 中键名「{k}」重复定义。", StatusKind.Warning);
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
                SetStatus(validation.Error ?? "客户档案校验失败。", StatusKind.Warning);
                return;
            }

            await _customerStore.UpsertAsync(target);
            _allCustomers = (await _customerStore.LoadAsync()).ToList();
            ApplyCustomerFilter(target.Id);

            var savedItem = CustomerItems.FirstOrDefault(i => i.Id == target.Id);
            if (savedItem != null)
            {
                LoadCustomerIntoEditor(savedItem);
            }

            OnPropertyChanged(nameof(HeaderSummaryText));
            var msg = $"客户档案“{target.Name}”已保存。";
            SetStatus(msg, StatusKind.Success);
            await TriggerAutoBackupAsync(msg);
        }
        catch (Exception ex)
        {
            SetStatus("保存客户档案失败：" + ex.Message, StatusKind.Error);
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
        if (!await _files.ConfirmAsync("删除客户档案", $"确定删除客户“{name}”？（不影响历史已签发授权码）", "删除", "取消"))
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
            var msg = $"客户档案“{name}”已删除。";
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
        SetStatus($"已选定客户“{item.Name}”，正在前往签发工作台…", StatusKind.Info);
        await AppShell.NavigateToSectionAsync("license");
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
        if (string.IsNullOrWhiteSpace(scope) || string.Equals(EditingScope, scope, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        FlushCurrentScopeToWorkingMap();
        EditingScope = scope;
        LoadScopeFromWorkingMap(scope);
    }

    [RelayCommand]
    private void AddSchemaField()
    {
        EditingScopeClaims.Add(new EditableClaimSchemaRow());
        IsProfileDirty = true;
    }

    [RelayCommand]
    private void AddSampleIntegerField()
    {
        var row = new EditableClaimSchemaRow
        {
            Key = "maxDevices",
            Label = "最大设备数",
            Description = "0 或留空表示不限制数量",
            SelectedValueType = EditableClaimSchemaRow.AllValueTypes.First(t => t.Value == ClaimValueType.Integer),
            DefaultValue = "0",
            MinValueText = "0",
        };
        EditingScopeClaims.Add(row);
        IsProfileDirty = true;
    }

    [RelayCommand]
    private void AddSampleSlugField()
    {
        var row = new EditableClaimSchemaRow
        {
            Key = "oemCode",
            Label = "渠道/品牌标识",
            Description = "小写字母、数字及 -_. 组合，留空不锁定",
            SelectedValueType = EditableClaimSchemaRow.AllValueTypes.First(t => t.Value == ClaimValueType.Slug),
            MaxLengthText = "64",
            ReservedValuesText = "universal, default",
        };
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
    private async Task SaveProfileAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!TryFlushCurrentScopeToWorkingMap(out var scopeErr))
        {
            SetStatus(scopeErr ?? "当前作用域配置有误。", StatusKind.Warning);
            return;
        }

        try
        {
            IsBusy = true;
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
            target.ScopePresets = CloneScopePresets(_workingScopePresets);
            target.ImportMappings = _workingImportMappings.ToList();
            target.UpdatedAtUtc = now;
            target.IsDeleted = false;

            var validation = DirectoryValidators.ValidateProductProfile(target, _allProfiles, _editingProfileId);
            if (!validation.IsValid)
            {
                SetStatus(validation.Error ?? "产品方案校验未通过。", StatusKind.Warning);
                return;
            }

            await _profileStore.UpsertAsync(target);
            _allProfiles = (await _profileStore.LoadAsync()).ToList();
            RebuildKnownClaimKeys();
            RebuildProfileItems(target.Id);

            var savedItem = ProfileItems.FirstOrDefault(i => i.Id == target.Id);
            if (savedItem != null)
            {
                LoadProfileIntoEditor(savedItem);
            }

            OnPropertyChanged(nameof(HeaderSummaryText));
            var msg = $"产品方案“{target.Name}”已保存。";
            SetStatus(msg, StatusKind.Success);
            await TriggerAutoBackupAsync(msg);
        }
        catch (Exception ex)
        {
            SetStatus("保存产品方案失败：" + ex.Message, StatusKind.Error);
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
            var msg = $"产品方案“{name}”已删除。";
            SetStatus(msg, StatusKind.Success);
            await TriggerAutoBackupAsync(msg);
        }
        catch (Exception ex)
        {
            SetStatus("删除产品方案失败：" + ex.Message, StatusKind.Error);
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
            var saved = await _files.SaveTextFileAsync(safeFileName, json, "产品方案 JSON", ".json");
            SetStatus(
                saved != null
                    ? $"已导出并复制方案“{item.Name}”JSON（不含任何私钥）：{saved}"
                    : $"已复制方案“{item.Name}”JSON 到剪贴板（未另存为文件）。",
                StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("导出方案 JSON 失败：" + ex.Message, StatusKind.Error);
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
            var json = await _files.PickTextFileAsync("选择产品方案 JSON 文件");
            if (json == null)
            {
                return;
            }

            var result = DirectoryValidators.ImportProductProfileJson(json, _allProfiles, _allKeys);
            if (!result.Success || result.Profile == null)
            {
                SetStatus(result.Error ?? "导入方案 JSON 失败。", StatusKind.Error);
                return;
            }

            IsBusy = true;
            await _profileStore.UpsertAsync(result.Profile);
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
                ? "（未匹配到同指纹本机密钥，请按需手动绑定）"
                : $"（已按公钥指纹自动关联密钥“{result.MatchedKeyName}”）";
            SetStatus($"已导入产品方案“{result.Profile.Name}”{keyHint}。", StatusKind.Success);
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
        SetStatus($"已选定方案“{item.Name}”，正在前往签发工作台…", StatusKind.Info);
        await AppShell.NavigateToSectionAsync("license");
    }

    // ==================== 内部辅助 ====================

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

    private void RebuildKeyOptions()
    {
        var currentKeyId = SelectedDefaultKeyOption?.KeyId;
        AvailableKeys.Clear();
        AvailableKeys.Add(new KeyPickerOption(null, "（不绑定默认密钥）"));
        foreach (var k in _allKeys)
        {
            var suffix = string.IsNullOrEmpty(k.PublicKeyFingerprint) ? string.Empty : $" · {k.PublicKeyFingerprint}";
            AvailableKeys.Add(new KeyPickerOption(k.Id, k.Name + suffix));
        }

        SelectedDefaultKeyOption = AvailableKeys.FirstOrDefault(o => o.KeyId == currentKeyId) ?? AvailableKeys[0];
    }

    private void RebuildKnownClaimKeys()
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _allProfiles)
        {
            foreach (var preset in p.ScopePresets.Values)
            {
                foreach (var field in preset.Claims ?? Enumerable.Empty<ClaimFieldSchema>())
                {
                    if (!string.IsNullOrWhiteSpace(field.Key))
                    {
                        keys.Add(field.Key.Trim());
                    }
                }
            }
        }

        KnownClaimKeys.Clear();
        foreach (var k in keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            KnownClaimKeys.Add(k);
        }

        OnPropertyChanged(nameof(HasKnownClaimKeys));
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
                CustomerDefaultClaims.Add(new EditableClaimPair(kv.Key, kv.Value));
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
            SetStatus("已切换为新建客户档案模式。", StatusKind.Info);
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
            SelectedDefaultKeyOption = AvailableKeys.FirstOrDefault(o => o.KeyId == item.Profile.DefaultKeyId) ?? AvailableKeys[0];

            _workingScopePresets = CloneScopePresets(item.Profile.ScopePresets);
            _workingImportMappings = item.Profile.ImportMappings?.ToList() ?? new();

            var initialScope = _workingScopePresets.Keys.FirstOrDefault() ?? LicenseScopes.Device;
            EditingScope = initialScope;
            LoadScopeFromWorkingMap(initialScope);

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
            SelectedDefaultKeyOption = AvailableKeys.FirstOrDefault();

            _workingScopePresets = new Dictionary<string, ScopePreset>(StringComparer.OrdinalIgnoreCase);
            _workingImportMappings = new();
            EditingScope = LicenseScopes.Device;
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
            SetStatus("已切换为新建产品方案模式：可按作用域分别配置 Claims 字段规则。", StatusKind.Info);
        }
    }

    private void LoadScopeFromWorkingMap(string scope)
    {
        var prevLoading = _loadingEditor;
        _loadingEditor = true;
        try
        {
            _workingScopePresets.TryGetValue(scope, out var preset);
            EditingScopeLicenseTypeOption = LicenseTypeOptions.FirstOrDefault(o =>
                string.Equals(o.Value, preset?.DefaultLicenseType, StringComparison.OrdinalIgnoreCase)) ?? LicenseTypeOptions[0];
            EditingScopeWarnDaysText = (preset?.DefaultWarnDays ?? 15).ToString(CultureInfo.InvariantCulture);

            EditingScopeClaims.Clear();
            if (preset?.Claims != null)
            {
                foreach (var schema in preset.Claims)
                {
                    EditingScopeClaims.Add(EditableClaimSchemaRow.FromSchema(schema));
                }
            }
        }
        finally
        {
            _loadingEditor = prevLoading;
        }
    }

    private void FlushCurrentScopeToWorkingMap() => TryFlushCurrentScopeToWorkingMap(out _);

    private bool TryFlushCurrentScopeToWorkingMap(out string? error)
    {
        error = null;
        if (!int.TryParse(EditingScopeWarnDaysText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var warnDays)
            || warnDays < 0 || warnDays > 3650)
        {
            error = "默认提前预警天数需为 0–3650 之间的整数。";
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

        _workingScopePresets[EditingScope] = new ScopePreset
        {
            DefaultLicenseType = EditingScopeLicenseTypeOption?.Value ?? LicenseTypes.Official,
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
            $"当前{targetName}有未保存修改，切换将丢失这些更改。是否放弃修改？",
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
            SetStatus($"{baseMsg} 但 WebDAV 自动备份失败：{res.Message}", StatusKind.Warning, autoDismiss: false);
        }
    }
}
