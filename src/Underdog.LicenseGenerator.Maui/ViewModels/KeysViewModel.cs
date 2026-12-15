using System.Collections.ObjectModel;
using System.Linq;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Maui.Models;
using Underdog.LicenseGenerator.Maui.Services;
using Underdog.LicenseSigning;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class KeysViewModel : ViewModelBase
{
    private readonly IKeyStore _keyStore;
    private readonly IFileService _files;
    private readonly IBackupCoordinator _backupCoordinator;
    private Guid? _editingId;

    public KeysViewModel(IKeyStore keyStore, IFileService files, IBackupCoordinator backupCoordinator)
    {
        _keyStore = keyStore;
        _files = files;
        _backupCoordinator = backupCoordinator;
        KeyRecords = new ObservableCollection<KeyRecord>();
        KeyName = string.Empty;
        KeyPrivate = string.Empty;
        KeyPublic = string.Empty;
    }

    public ObservableCollection<KeyRecord> KeyRecords { get; }

    [ObservableProperty]
    public partial KeyRecord? SelectedRecord { get; set; }

    [ObservableProperty]
    public partial string KeyName { get; set; }

    [ObservableProperty]
    public partial string KeyPrivate { get; set; }

    [ObservableProperty]
    public partial string KeyPublic { get; set; }

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    public async Task InitializeAsync()
    {
        // 每次都从存储重读，保证从“备份与恢复”页恢复记录后回到本页能看到新数据。
        var selectedId = SelectedRecord?.Id;
        await ReloadAsync();
        SelectedRecord = selectedId.HasValue
            ? KeyRecords.FirstOrDefault(record => record.Id == selectedId) ?? KeyRecords.FirstOrDefault()
            : KeyRecords.FirstOrDefault();
    }

    partial void OnSelectedRecordChanged(KeyRecord? value)
    {
        if (value == null)
        {
            return;
        }

        _editingId = value.Id;
        IsEditing = true;
        KeyName = value.Name;
        KeyPrivate = NormalizeLineEndings(value.PrivateKey);
        KeyPublic = NormalizeLineEndings(value.PublicKey);
    }

    [RelayCommand]
    private void NewKey()
    {
        _editingId = null;
        IsEditing = false;
        KeyName = string.Empty;
        KeyPrivate = string.Empty;
        KeyPublic = string.Empty;
        SelectedRecord = null;
        SetStatus("请输入名称和私钥/公钥，或先生成密钥对。", StatusKind.Info);
    }

    [RelayCommand]
    private void GenerateKeyPair()
    {
        try
        {
            var keys = LicenseSigner.GenerateKeyPair();
            var wasEditingExisting = _editingId.HasValue || SelectedRecord != null;
            _editingId = null;
            IsEditing = false;
            SelectedRecord = null;
            KeyName = wasEditingExisting || string.IsNullOrWhiteSpace(KeyName)
                ? "新密钥 " + DateTime.Now.ToString("yyyyMMdd-HHmmss")
                : KeyName;
            KeyPrivate = NormalizeLineEndings(keys.privatePem);
            KeyPublic = NormalizeLineEndings(keys.publicPem);
            SetStatus("已生成 RSA 密钥对，请确认名称后点击“保存密钥”。", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("生成密钥对失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task RenameSelectedAsync()
    {
        if (SelectedRecord == null)
        {
            SetStatus("请先选择一条已保存的密钥记录。", StatusKind.Warning);
            return;
        }

        var current = SelectedRecord;
        var input = await _files.PromptAsync(
            "修改密钥名称",
            "请输入新的密钥记录名称：",
            initialValue: current.Name,
            placeholder: "例如：客户A-2026");

        if (input == null)
        {
            return;
        }

        var trimmed = input.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            SetStatus("密钥名称不能为空。", StatusKind.Warning);
            return;
        }

        if (string.Equals(trimmed, current.Name, StringComparison.Ordinal))
        {
            SetStatus("密钥名称未变更。", StatusKind.Info);
            return;
        }

        try
        {
            var records = (await _keyStore.LoadAsync()).ToList();
            var target = records.FirstOrDefault(record => record.Id == current.Id);
            if (target == null)
            {
                SetStatus("未找到对应的密钥记录，请重试。", StatusKind.Warning);
                await ReloadAsync();
                return;
            }

            target.Name = trimmed;
            await _keyStore.SaveAsync(records);
            await ReloadAsync();

            SelectedRecord = KeyRecords.FirstOrDefault(record => record.Id == target.Id);
            _editingId = target.Id;
            IsEditing = true;
            KeyName = target.Name;
            SetStatus($"密钥名称已修改为“{trimmed}”。", StatusKind.Success);

            _ = _backupCoordinator.AutoBackupIfEnabledAsync();
        }
        catch (Exception ex)
        {
            SetStatus("修改密钥名称失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private void EditSelected()
    {
        if (SelectedRecord == null)
        {
            SetStatus("请先选择一条密钥记录。", StatusKind.Warning);
            return;
        }

        _editingId = SelectedRecord.Id;
        IsEditing = true;
        KeyName = SelectedRecord.Name;
        KeyPrivate = NormalizeLineEndings(SelectedRecord.PrivateKey);
        KeyPublic = NormalizeLineEndings(SelectedRecord.PublicKey);
        SetStatus("正在编辑：" + SelectedRecord.Name, StatusKind.Info);
    }

    [RelayCommand]
    private async Task SaveKeyAsync()
    {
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
            await ReloadAsync();

            SelectedRecord = KeyRecords.FirstOrDefault(record => record.Id == target.Id);
            _editingId = target.Id;
            IsEditing = true;
            SetStatus("密钥记录已保存。", StatusKind.Success);

            // 设置页开启“数据变化后自动备份”时，后台静默上传一份备份。
            _ = _backupCoordinator.AutoBackupIfEnabledAsync();
        }
        catch (Exception ex)
        {
            SetStatus("保存密钥失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        if (SelectedRecord == null)
        {
            SetStatus("请先选择一条密钥记录。", StatusKind.Warning);
            return;
        }

        var name = SelectedRecord.Name;
        var id = SelectedRecord.Id;
        if (!await _files.ConfirmAsync("删除密钥", $"确定删除“{name}”？", "删除", "取消"))
        {
            return;
        }

        try
        {
            var records = (await _keyStore.LoadAsync())
                .Where(record => record.Id != id)
                .ToList();
            await _keyStore.SaveAsync(records);

            NewKey();
            await ReloadAsync();
            SetStatus("密钥记录已删除。", StatusKind.Success);

            _ = _backupCoordinator.AutoBackupIfEnabledAsync();
        }
        catch (Exception ex)
        {
            SetStatus("删除密钥失败：" + ex.Message, StatusKind.Error);
        }
    }

    private async Task ReloadAsync()
    {
        var records = await _keyStore.LoadAsync();
        KeyRecords.Clear();
        foreach (var record in records)
        {
            KeyRecords.Add(record);
        }
    }

    private static string NormalizeLineEndings(string? value)
        => string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace("\r", "\n", StringComparison.Ordinal)
                .Replace("\n", Environment.NewLine, StringComparison.Ordinal);
}
