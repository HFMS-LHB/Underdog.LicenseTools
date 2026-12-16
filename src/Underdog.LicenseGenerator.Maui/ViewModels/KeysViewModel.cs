using System.Collections.ObjectModel;
using System.Linq;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Maui.Models;
using Underdog.LicenseGenerator.Maui.Services;
using Underdog.LicenseSigning;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class KeyRecordItem : ObservableObject
{
    public KeyRecordItem(KeyRecord record, bool isSelected, bool isActiveForSigning)
    {
        Record = record;
        IsSelected = isSelected;
        IsActiveForSigning = isActiveForSigning;
    }

    public KeyRecord Record { get; }

    public Guid Id => Record.Id;

    public string Name => Record.Name;

    public bool HasPrivateKey => !string.IsNullOrWhiteSpace(Record.PrivateKey);

    public bool HasPublicKey => !string.IsNullOrWhiteSpace(Record.PublicKey);

    public string PrivateBadgeText => HasPrivateKey ? "私钥 ✓" : "无私钥";

    public string PublicBadgeText => HasPublicKey ? "公钥 ✓" : "无公钥";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsActiveForSigning { get; set; }
}

public partial class KeysViewModel : ViewModelBase
{
    private readonly IKeyStore _keyStore;
    private readonly IFileService _files;
    private readonly IBackupCoordinator _backupCoordinator;
    private readonly LicenseWorkspace _workspace;

    private Guid? _editingId;
    private string _snapshotName = string.Empty;
    private string _snapshotPrivate = string.Empty;
    private string _snapshotPublic = string.Empty;
    private bool _suppressDirtyCheck;

    public KeysViewModel(
        IKeyStore keyStore,
        IFileService files,
        IBackupCoordinator backupCoordinator,
        LicenseWorkspace workspace)
    {
        _keyStore = keyStore;
        _files = files;
        _backupCoordinator = backupCoordinator;
        _workspace = workspace;

        KeyItems = new ObservableCollection<KeyRecordItem>();
        KeyName = string.Empty;
        KeyPrivate = string.Empty;
        KeyPublic = string.Empty;
        IsPrivateKeyRevealed = true;
    }

    public ObservableCollection<KeyRecordItem> KeyItems { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRecord))]
    [NotifyPropertyChangedFor(nameof(EditorTitleText))]
    public partial KeyRecordItem? SelectedItem { get; set; }

    public bool HasSelectedRecord => SelectedItem != null;

    public bool HasAnyRecords => KeyItems.Count > 0;

    public string KeyCountText => KeyItems.Count == 0
        ? "暂无密钥记录"
        : $"共 {KeyItems.Count} 条密钥记录";

    public string EditorTitleText => _editingId.HasValue
        ? $"编辑密钥：{(string.IsNullOrWhiteSpace(_snapshotName) ? KeyName : _snapshotName)}"
        : "新建密钥记录";

    [ObservableProperty]
    public partial string KeyName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditorPrivateKey))]
    [NotifyPropertyChangedFor(nameof(PrivateKeyMaskSummary))]
    public partial string KeyPrivate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditorPublicKey))]
    public partial string KeyPublic { get; set; }

    public bool HasEditorPrivateKey => !string.IsNullOrWhiteSpace(KeyPrivate);

    public bool HasEditorPublicKey => !string.IsNullOrWhiteSpace(KeyPublic);

    public string PrivateKeyMaskSummary => HasEditorPrivateKey
        ? $"已存储 RSA 私钥（约 {KeyPrivate.Trim().Length} 字符，默认隐藏以防误触或窥屏）"
        : "尚未填写私钥";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RevealPrivateKeyButtonText))]
    public partial bool IsPrivateKeyRevealed { get; set; }

    public string RevealPrivateKeyButtonText => IsPrivateKeyRevealed
        ? "隐藏私钥原文"
        : "显示 / 编辑私钥原文";

    [ObservableProperty]
    public partial bool IsDirty { get; set; }

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    partial void OnKeyNameChanged(string value) => UpdateDirtyState();

    partial void OnKeyPrivateChanged(string value) => UpdateDirtyState();

    partial void OnKeyPublicChanged(string value) => UpdateDirtyState();

    public async Task InitializeAsync()
    {
        // 如果用户正在编辑且有未保存更改，仅刷新列表但不强行覆写编辑区。
        var currentEditingId = _editingId;
        var keepUnsavedForm = IsDirty;

        await ReloadListAsync(currentEditingId);

        if (keepUnsavedForm)
        {
            return;
        }

        if (currentEditingId.HasValue)
        {
            var matched = KeyItems.FirstOrDefault(i => i.Id == currentEditingId.Value);
            if (matched != null)
            {
                LoadItemIntoEditor(matched);
                return;
            }
        }

        if (KeyItems.Count > 0)
        {
            var active = _workspace.ActiveKeyId.HasValue
                ? KeyItems.FirstOrDefault(i => i.Id == _workspace.ActiveKeyId.Value)
                : null;
            LoadItemIntoEditor(active ?? KeyItems[0]);
        }
        else
        {
            ResetEditorForNew(showStatus: false);
        }
    }

    [RelayCommand]
    private async Task SelectItemAsync(KeyRecordItem? item)
    {
        if (item == null)
        {
            return;
        }

        if (_editingId == item.Id && !IsDirty)
        {
            return;
        }

        if (IsDirty && !await ConfirmDiscardChangesAsync())
        {
            return;
        }

        LoadItemIntoEditor(item);
    }

    [RelayCommand]
    private async Task NewKeyAsync()
    {
        if (IsDirty && !await ConfirmDiscardChangesAsync())
        {
            return;
        }

        ResetEditorForNew(showStatus: true);
    }

    [RelayCommand]
    private void TogglePrivateKeyReveal()
    {
        IsPrivateKeyRevealed = !IsPrivateKeyRevealed;
    }

    [RelayCommand]
    private async Task GenerateKeyPairAsync()
    {
        if (IsDirty && !await ConfirmDiscardChangesAsync())
        {
            return;
        }

        try
        {
            IsBusy = true;
            var keys = await Task.Run(() => LicenseSigner.GenerateKeyPair());
            var wasEditingExisting = _editingId.HasValue || SelectedItem != null;

            _suppressDirtyCheck = true;
            try
            {
                _editingId = null;
                IsEditing = false;
                UpdateSelectionFlags(null);
                SelectedItem = null;
                _snapshotName = string.Empty;
                _snapshotPrivate = string.Empty;
                _snapshotPublic = string.Empty;

                KeyName = wasEditingExisting || string.IsNullOrWhiteSpace(KeyName)
                    ? "新密钥 " + DateTime.Now.ToString("yyyyMMdd-HHmmss")
                    : KeyName;
                KeyPrivate = NormalizeLineEndings(keys.privatePem);
                KeyPublic = NormalizeLineEndings(keys.publicPem);
                IsPrivateKeyRevealed = true;
            }
            finally
            {
                _suppressDirtyCheck = false;
            }

            UpdateDirtyState();
            OnPropertyChanged(nameof(EditorTitleText));
            SetStatus("已生成新的 RSA 密钥对，请确认名称后点击“保存密钥”。", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("生成密钥对失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveKeyAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(KeyName))
        {
            SetStatus("请输入密钥名称。", StatusKind.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(KeyPrivate) && string.IsNullOrWhiteSpace(KeyPublic))
        {
            SetStatus("私钥和公钥不能同时为空。", StatusKind.Warning);
            return;
        }

        try
        {
            IsBusy = true;
            var records = (await _keyStore.LoadAsync()).ToList();
            var target = _editingId.HasValue
                ? records.FirstOrDefault(record => record.Id == _editingId.Value)
                : null;

            if (target == null)
            {
                target = new KeyRecord { Id = Guid.NewGuid() };
                records.Add(target);
            }

            target.Name = KeyName.Trim();
            target.PrivateKey = KeyPrivate.Trim();
            target.PublicKey = KeyPublic.Trim();

            await _keyStore.SaveAsync(records);

            // 若保存的正是当前签发中的密钥，同步刷新工作区内存。
            if (_workspace.ActiveKeyId == target.Id)
            {
                _workspace.ActiveKeyName = target.Name;
                if (!string.IsNullOrWhiteSpace(target.PrivateKey))
                {
                    _workspace.PrivateKey = target.PrivateKey;
                }
                _workspace.PublicKey = target.PublicKey;
            }

            await ReloadListAsync(target.Id);
            var savedItem = KeyItems.FirstOrDefault(i => i.Id == target.Id);
            if (savedItem != null)
            {
                LoadItemIntoEditor(savedItem);
            }

            SetStatus($"密钥记录“{target.Name}”已保存。", StatusKind.Success);
            _ = _backupCoordinator.AutoBackupIfEnabledAsync();
        }
        catch (Exception ex)
        {
            SetStatus("保存密钥失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CopyPublicKeyAsync()
    {
        if (string.IsNullOrWhiteSpace(KeyPublic))
        {
            SetStatus("当前记录没有可复制的公钥。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(KeyPublic.Trim());
        SetStatus("公钥 PEM 已复制，可直接嵌入客户端代码。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task CopyItemPublicKeyAsync(KeyRecordItem? item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.Record.PublicKey))
        {
            SetStatus("该记录未配置公钥。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(item.Record.PublicKey.Trim());
        SetStatus($"已复制“{item.Name}”的公钥 PEM。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task UseForSigningAsync()
    {
        if (SelectedItem == null)
        {
            SetStatus("请先保存或选择一条已存密钥记录。", StatusKind.Warning);
            return;
        }

        await UseItemForSigningAsync(SelectedItem);
    }

    [RelayCommand]
    private async Task UseItemForSigningAsync(KeyRecordItem? item)
    {
        if (item == null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(item.Record.PrivateKey))
        {
            SetStatus($"“{item.Name}”没有私钥，无法用于签发授权。", StatusKind.Warning);
            return;
        }

        _workspace.PrivateKey = item.Record.PrivateKey.Trim();
        _workspace.PublicKey = item.Record.PublicKey.Trim();
        _workspace.ActiveKeyId = item.Id;
        _workspace.ActiveKeyName = item.Name;

        foreach (var entry in KeyItems)
        {
            entry.IsActiveForSigning = entry.Id == item.Id;
        }

        SetStatus($"已将“{item.Name}”设为当前签发密钥。", StatusKind.Success);
        await AppShell.NavigateToSectionAsync("license");
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        if (IsBusy || SelectedItem == null)
        {
            SetStatus("请先选择一条已保存的密钥记录。", StatusKind.Warning);
            return;
        }

        var name = SelectedItem.Name;
        var id = SelectedItem.Id;
        if (!await _files.ConfirmAsync("删除密钥", $"确定永久删除密钥记录“{name}”？\n删除后将无法用该私钥继续签发或兼容既有配置。", "删除", "取消"))
        {
            return;
        }

        try
        {
            IsBusy = true;
            var records = (await _keyStore.LoadAsync())
                .Where(record => record.Id != id)
                .ToList();
            await _keyStore.SaveAsync(records);

            if (_workspace.ActiveKeyId == id)
            {
                _workspace.ActiveKeyId = null;
            }

            await ReloadListAsync(null);
            if (KeyItems.Count > 0)
            {
                LoadItemIntoEditor(KeyItems[0]);
            }
            else
            {
                ResetEditorForNew(showStatus: false);
            }

            SetStatus($"密钥记录“{name}”已删除。", StatusKind.Success);
            _ = _backupCoordinator.AutoBackupIfEnabledAsync();
        }
        catch (Exception ex)
        {
            SetStatus("删除密钥失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void LoadItemIntoEditor(KeyRecordItem item)
    {
        _suppressDirtyCheck = true;
        try
        {
            _editingId = item.Id;
            IsEditing = true;
            SelectedItem = item;
            UpdateSelectionFlags(item.Id);

            var normPriv = NormalizeLineEndings(item.Record.PrivateKey);
            var normPub = NormalizeLineEndings(item.Record.PublicKey);

            _snapshotName = item.Record.Name;
            _snapshotPrivate = normPriv;
            _snapshotPublic = normPub;

            KeyName = _snapshotName;
            KeyPrivate = _snapshotPrivate;
            KeyPublic = _snapshotPublic;

            // 已有私钥默认掩码折叠，防止误改或窥屏；无私钥时直接展开方便粘贴。
            IsPrivateKeyRevealed = string.IsNullOrWhiteSpace(normPriv);
            IsDirty = false;
        }
        finally
        {
            _suppressDirtyCheck = false;
        }

        OnPropertyChanged(nameof(EditorTitleText));
    }

    private void ResetEditorForNew(bool showStatus)
    {
        _suppressDirtyCheck = true;
        try
        {
            _editingId = null;
            IsEditing = false;
            SelectedItem = null;
            UpdateSelectionFlags(null);

            _snapshotName = string.Empty;
            _snapshotPrivate = string.Empty;
            _snapshotPublic = string.Empty;

            KeyName = string.Empty;
            KeyPrivate = string.Empty;
            KeyPublic = string.Empty;
            IsPrivateKeyRevealed = true;
            IsDirty = false;
        }
        finally
        {
            _suppressDirtyCheck = false;
        }

        OnPropertyChanged(nameof(EditorTitleText));
        if (showStatus)
        {
            SetStatus("已切换为新建模式：请输入名称与密钥，或点击“生成密钥对”。", StatusKind.Info);
        }
    }

    private async Task ReloadListAsync(Guid? selectedId)
    {
        var records = await _keyStore.LoadAsync();
        KeyItems.Clear();
        foreach (var record in records)
        {
            var isSelected = selectedId.HasValue && record.Id == selectedId.Value;
            var isActive = _workspace.ActiveKeyId.HasValue && record.Id == _workspace.ActiveKeyId.Value;
            KeyItems.Add(new KeyRecordItem(record, isSelected, isActive));
        }

        OnPropertyChanged(nameof(HasAnyRecords));
        OnPropertyChanged(nameof(KeyCountText));
    }

    private void UpdateSelectionFlags(Guid? selectedId)
    {
        foreach (var item in KeyItems)
        {
            item.IsSelected = selectedId.HasValue && item.Id == selectedId.Value;
            item.IsActiveForSigning = _workspace.ActiveKeyId.HasValue && item.Id == _workspace.ActiveKeyId.Value;
        }
    }

    private void UpdateDirtyState()
    {
        if (_suppressDirtyCheck)
        {
            return;
        }

        IsDirty = !string.Equals(KeyName, _snapshotName, StringComparison.Ordinal)
            || !string.Equals(KeyPrivate, _snapshotPrivate, StringComparison.Ordinal)
            || !string.Equals(KeyPublic, _snapshotPublic, StringComparison.Ordinal);
    }

    private Task<bool> ConfirmDiscardChangesAsync()
        => _files.ConfirmAsync(
            "未保存的更改",
            "当前密钥表单有未保存的修改，继续操作将丢失这些修改。是否放弃修改？",
            "放弃修改",
            "返回编辑");

    private static string NormalizeLineEndings(string? value)
        => string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace("\r", "\n", StringComparison.Ordinal)
                .Replace("\n", Environment.NewLine, StringComparison.Ordinal);
}
