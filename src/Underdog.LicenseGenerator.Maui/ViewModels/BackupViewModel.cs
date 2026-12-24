using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Core.Storage;
using Underdog.LicenseGenerator.Maui.Models;
using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class BackupViewModel : ViewModelBase, IDisposable
{
    private readonly WorkspaceInitializer _initializer;
    private readonly IWebDavBackupService _backup;
    private readonly IWebDavSettingsStore _settingsStore;
    private readonly IKeyStore _keyStore;
    private readonly IKeyRepository _keyRepository;
    private readonly IProductProfileRepository _profileRepository;
    private readonly ICustomerRepository _customerRepository;
    private readonly ILedgerRepository _ledgerRepository;
    private readonly IFileService _files;
    private readonly LicenseWorkspace _workspace;
    private readonly List<RemoteBackupItem> _allBackups = new();

    private const int BackupPageSize = 8;

    private bool _loadingSettings;
    private int _visibleBackupCount;
    private Timer? _settingsSaveTimer;
    private WebDavSettings? _pendingSettings;
    private bool _disposed;
    private DateTimeOffset? _lastBackupUtc;
    private string? _lastBackupFileName;

    public BackupViewModel(
        WorkspaceInitializer initializer,
        IWebDavBackupService backup,
        IWebDavSettingsStore settingsStore,
        IKeyStore keyStore,
        IKeyRepository keyRepository,
        IProductProfileRepository profileRepository,
        ICustomerRepository customerRepository,
        ILedgerRepository ledgerRepository,
        IFileService files,
        LicenseWorkspace workspace)
    {
        _initializer = initializer;
        _backup = backup;
        _settingsStore = settingsStore;
        _keyStore = keyStore;
        _keyRepository = keyRepository;
        _profileRepository = profileRepository;
        _customerRepository = customerRepository;
        _ledgerRepository = ledgerRepository;
        _files = files;
        _workspace = workspace;

        _loadingSettings = true;
        try
        {
            WebDavServerUrl = string.Empty;
            WebDavBackupFolder = string.Empty;
            WebDavUserName = string.Empty;
            WebDavPassword = string.Empty;
            IncludeLedgerInBackup = true;
            EncryptBackup = false;
            BackupPassphrase = string.Empty;
            MaxRetainedBackupsText = "30";
            IsPasswordHidden = true;
            IsPassphraseHidden = true;
            SettingsSavedHint = string.Empty;
            LastBackupText = "尚未备份";
            EmptyListText = "填写地址后点击刷新";
            BackupCountText = string.Empty;
            RemoteBackups = new ObservableCollection<RemoteBackupItem>();
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    public ObservableCollection<RemoteBackupItem> RemoteBackups { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackupTargetPreviewText))]
    public partial string WebDavServerUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackupTargetPreviewText))]
    public partial string WebDavBackupFolder { get; set; }

    [ObservableProperty]
    public partial string WebDavUserName { get; set; }

    [ObservableProperty]
    public partial string WebDavPassword { get; set; }

    [ObservableProperty]
    public partial bool WebDavAutoBackup { get; set; }

    [ObservableProperty]
    public partial bool IncludeLedgerInBackup { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEncryptionActive))]
    [NotifyPropertyChangedFor(nameof(SecurityBannerText))]
    public partial bool EncryptBackup { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEncryptionActive))]
    [NotifyPropertyChangedFor(nameof(SecurityBannerText))]
    public partial string BackupPassphrase { get; set; }

    [ObservableProperty]
    public partial string MaxRetainedBackupsText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordToggleText))]
    public partial bool IsPasswordHidden { get; set; }

    public string PasswordToggleText => IsPasswordHidden ? "显示" : "隐藏";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PassphraseToggleText))]
    public partial bool IsPassphraseHidden { get; set; }

    public string PassphraseToggleText => IsPassphraseHidden ? "显示" : "隐藏";

    public bool IsEncryptionActive => EncryptBackup && !string.IsNullOrWhiteSpace(BackupPassphrase);

    public string SecurityBannerText => IsEncryptionActive
        ? string.Empty
        : "⚠ 未开启加密，建议设置备份口令";

    [ObservableProperty]
    public partial string SettingsSavedHint { get; set; }

    [ObservableProperty]
    public partial string LastBackupText { get; set; }

    [ObservableProperty]
    public partial string EmptyListText { get; set; }

    [ObservableProperty]
    public partial string BackupCountText { get; set; }

    public bool HasMoreBackups => _visibleBackupCount < _allBackups.Count;

    public string BackupSourceText => "当前设备来源：" + WebDavBackupService.PlatformName;

    public string BackupTargetPreviewText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(WebDavServerUrl))
            {
                return string.Empty;
            }

            return WebDavBackupService.TryBuildBackupDirectoryUri(
                    WebDavServerUrl,
                    WebDavBackupFolder,
                    out var backupUri,
                    out var error)
                ? $"实际备份目录：{backupUri}"
                : $"⚠ {error}";
        }
    }

    public async Task RefreshOnAppearingAsync()
    {
        await LoadSettingsAsync();
        if (WebDavBackupService.IsConfigured(BuildSettings()))
        {
            await RefreshBackupsCoreAsync(updateStatus: false);
        }
    }

    partial void OnWebDavServerUrlChanged(string value) => ScheduleSettingsSave();
    partial void OnWebDavBackupFolderChanged(string value) => ScheduleSettingsSave();
    partial void OnWebDavUserNameChanged(string value) => ScheduleSettingsSave();
    partial void OnWebDavPasswordChanged(string value) => ScheduleSettingsSave();
    partial void OnWebDavAutoBackupChanged(bool value) => ScheduleSettingsSave();
    partial void OnIncludeLedgerInBackupChanged(bool value) => ScheduleSettingsSave();
    partial void OnEncryptBackupChanged(bool value) => ScheduleSettingsSave();
    partial void OnBackupPassphraseChanged(string value) => ScheduleSettingsSave();
    partial void OnMaxRetainedBackupsTextChanged(string value) => ScheduleSettingsSave();

    [RelayCommand]
    private void TogglePasswordVisibility() => IsPasswordHidden = !IsPasswordHidden;

    [RelayCommand]
    private void TogglePassphraseVisibility() => IsPassphraseHidden = !IsPassphraseHidden;

    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var settings = BuildSettings();
        if (!WebDavBackupService.IsConfigured(settings))
        {
            SetStatus("请先填写 WebDAV 地址。", StatusKind.Warning);
            return;
        }

        try
        {
            await _settingsStore.SaveAsync(settings);
            SettingsSavedHint = "✓ 配置已保存";
        }
        catch (Exception ex)
        {
            SettingsSavedHint = "⚠ 配置保存失败";
            SetStatus("保存 WebDAV 配置失败：" + ex.Message, StatusKind.Error);
            return;
        }

        IsBusy = true;
        SetStatus("正在测试连接…", StatusKind.Info, autoDismiss: false);
        try
        {
            var result = await _backup.TestConnectionAsync(settings);
            SetStatus(result.Message, result.Success ? StatusKind.Success : StatusKind.Error);
        }
        catch (Exception ex)
        {
            SetStatus("连接测试失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task BackupNowAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var settings = BuildSettings();
        if (!WebDavBackupService.IsConfigured(settings))
        {
            SetStatus("请先填写 WebDAV 地址。", StatusKind.Warning);
            return;
        }

        if (settings.EncryptBackup && string.IsNullOrWhiteSpace(settings.BackupPassphrase))
        {
            SetStatus("请先填写备份加密口令", StatusKind.Warning);
            return;
        }

        try
        {
            await _settingsStore.SaveAsync(settings);
            SettingsSavedHint = "✓ 配置已保存";
        }
        catch (Exception ex)
        {
            SettingsSavedHint = "⚠ 配置保存失败";
            SetStatus("保存 WebDAV 配置失败：" + ex.Message, StatusKind.Error);
            return;
        }

        WorkspaceBackupDocumentV2 doc;
        try
        {
            await _initializer.EnsureInitializedAsync();
            var snapshot = await LoadLocalSnapshotAsync(settings.IncludeLedgerInBackup);
            if (snapshot.Keys.Count == 0
                && snapshot.ProductProfiles.Count == 0
                && snapshot.Customers.Count == 0
                && snapshot.Records.Count == 0)
            {
                SetStatus("当前暂无可备份的数据", StatusKind.Warning);
                return;
            }

            doc = new WorkspaceBackupDocumentV2
            {
                IncludesLedger = settings.IncludeLedgerInBackup,
                Snapshot = snapshot,
            };
        }
        catch (Exception ex)
        {
            SetStatus("读取本地工作区数据失败：" + ex.Message, StatusKind.Error);
            return;
        }

        IsBusy = true;
        SetStatus("正在备份…", StatusKind.Info, autoDismiss: false);
        WebDavBackupResult? result = null;
        try
        {
            result = await _backup.BackupWorkspaceAsync(settings, doc);
            if (result.Success)
            {
                await RememberBackupAsync(result.FileName);
            }
        }
        catch (Exception ex)
        {
            SetStatus("备份失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }

        if (result is { Success: true })
        {
            await RefreshBackupsCoreAsync(updateStatus: false);
            SetStatus(result.Message, StatusKind.Success);
        }
        else if (result != null)
        {
            SetStatus(result.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private Task RefreshBackupsAsync() => RefreshBackupsCoreAsync(updateStatus: true);

    private async Task RefreshBackupsCoreAsync(bool updateStatus)
    {
        if (IsBusy)
        {
            return;
        }

        var settings = BuildSettings();
        if (!WebDavBackupService.IsConfigured(settings))
        {
            _allBackups.Clear();
            _visibleBackupCount = 0;
            RemoteBackups.Clear();
            BackupCountText = string.Empty;
            OnPropertyChanged(nameof(HasMoreBackups));
            EmptyListText = "填写地址后点击刷新";
            return;
        }

        IsBusy = true;
        try
        {
            var list = await _backup.ListBackupsAsync(settings);
            _allBackups.Clear();
            RemoteBackups.Clear();
            if (!list.Success)
            {
                _visibleBackupCount = 0;
                BackupCountText = string.Empty;
                OnPropertyChanged(nameof(HasMoreBackups));
                EmptyListText = list.Message;
                if (updateStatus)
                {
                    SetStatus(list.Message, StatusKind.Error);
                }

                return;
            }

            foreach (var entry in list.Entries)
            {
                _allBackups.Add(new RemoteBackupItem(entry));
            }

            _visibleBackupCount = Math.Min(BackupPageSize, _allBackups.Count);
            RefreshVisibleBackups();
            EmptyListText = _allBackups.Count == 0
                ? (string.IsNullOrWhiteSpace(list.Message) ? "云端还没有备份文件。" : list.Message)
                : string.Empty;
            BackupCountText = BuildBackupCountText();
            OnPropertyChanged(nameof(HasMoreBackups));
            if (updateStatus)
            {
                SetStatus(list.Message, _allBackups.Count == 0 ? StatusKind.Info : StatusKind.Success);
            }
        }
        catch (Exception ex)
        {
            EmptyListText = "获取备份列表失败。";
            if (updateStatus)
            {
                SetStatus("获取备份列表失败：" + ex.Message, StatusKind.Error);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void LoadMoreBackups()
    {
        if (!HasMoreBackups)
        {
            return;
        }

        _visibleBackupCount = Math.Min(_visibleBackupCount + BackupPageSize, _allBackups.Count);
        RefreshVisibleBackups();
        BackupCountText = BuildBackupCountText();
        OnPropertyChanged(nameof(HasMoreBackups));
    }

    [RelayCommand]
    private async Task DeleteRemoteBackupAsync(RemoteBackupItem? item)
    {
        if (IsBusy || item == null)
        {
            return;
        }

        var settings = BuildSettings();
        if (!WebDavBackupService.IsConfigured(settings))
        {
            SetStatus("请先填写 WebDAV 地址。", StatusKind.Warning);
            return;
        }

        if (!await _files.ConfirmAsync(
                "删除云端备份",
                $"确定从 WebDAV 永久删除备份文件？\n{item.FileName}",
                "删除",
                "取消"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var res = await _backup.DeleteBackupAsync(settings, item.Entry);
            if (!res.Success)
            {
                SetStatus(res.Message, StatusKind.Error);
                return;
            }

            _allBackups.Remove(item);
            _visibleBackupCount = Math.Min(_visibleBackupCount, _allBackups.Count);
            RefreshVisibleBackups();
            BackupCountText = BuildBackupCountText();
            EmptyListText = _allBackups.Count == 0 ? "云端还没有备份文件。" : string.Empty;
            OnPropertyChanged(nameof(HasMoreBackups));
            SetStatus(res.Message, StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("删除云端备份失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreAsync(RemoteBackupItem? item)
    {
        if (IsBusy || item == null)
        {
            return;
        }

        var settings = BuildSettings();
        if (!WebDavBackupService.IsConfigured(settings))
        {
            SetStatus("请先填写 WebDAV 地址。", StatusKind.Warning);
            return;
        }

        IsBusy = true;
        try
        {
            SetStatus("正在下载 " + item.FileName + "…", StatusKind.Info, autoDismiss: false);
            var download = await _backup.DownloadRawBackupAsync(settings, item.Entry);
            if (!download.Success || string.IsNullOrEmpty(download.RawJson) || download.Inspection == null)
            {
                SetStatus(download.Message, StatusKind.Error);
                return;
            }

            if (download.Inspection.Kind == BackupFormatKind.LegacyV1Keys)
            {
                await RestoreLegacyV1Async(item, download.LegacyDocument);
                return;
            }

            WorkspaceBackupDocumentV2? doc = null;
            if (download.Inspection.Kind == BackupFormatKind.V2Encrypted)
            {
                // 优先尝试本机保存的备份口令；若为空或不匹配则弹窗输入
                var passphrase = settings.BackupPassphrase;
                if (!string.IsNullOrEmpty(passphrase))
                {
                    try
                    {
                        doc = WorkspaceBackupCodec.DeserializeV2(download.RawJson, passphrase);
                    }
                    catch (CryptographicException)
                    {
                        doc = null;
                    }
                }

                if (doc == null)
                {
                    var entered = await _files.PromptAsync(
                        "输入解密口令",
                        "请输入备份加密口令：",
                        placeholder: "加密口令");
                    if (string.IsNullOrEmpty(entered))
                    {
                        SetStatus("已取消恢复", StatusKind.Info);
                        return;
                    }

                    try
                    {
                        doc = WorkspaceBackupCodec.DeserializeV2(download.RawJson, entered);
                    }
                    catch (CryptographicException)
                    {
                        SetStatus("口令错误或文件损坏，请重试", StatusKind.Error);
                        return;
                    }
                }
            }
            else
            {
                doc = WorkspaceBackupCodec.DeserializeV2(download.RawJson, passphrase: null);
            }

            await _initializer.EnsureInitializedAsync();
            var localSnapshot = await LoadLocalSnapshotAsync(includeLedger: true);
            var merge = WorkspaceBackupMerger.Merge(localSnapshot, doc.Snapshot);

            var summary =
                $"备份：{item.FileName}\n" +
                $"来源：{DisplaySource(doc.Source)}（{(download.Inspection.Kind == BackupFormatKind.V2Encrypted ? "已加密" : "未加密")}）\n" +
                $"• 密钥：新增 {merge.KeysAdded} / 更新 {merge.KeysUpdated} / 改名 {merge.KeysRenamed}\n" +
                $"• 产品方案：新增 {merge.ProfilesAdded} / 更新 {merge.ProfilesUpdated} / 改名 {merge.ProfilesRenamed}\n" +
                $"• 客户档案：新增 {merge.CustomersAdded} / 更新 {merge.CustomersUpdated} / 改名 {merge.CustomersRenamed}\n" +
                $"• 签发台账：新增 {merge.RecordsAdded} 条";

            if (merge.Details.Count > 0)
            {
                summary += "\n\n改名明细：\n" + string.Join("\n", merge.Details.Take(8));
            }

            if (merge.TotalChanges == 0)
            {
                SetStatus("本机数据与备份一致，无需恢复", StatusKind.Info);
                await _files.ShowAlertAsync("合并恢复预览", summary + "\n\n没有新增或待更新的数据。");
                return;
            }

            if (!await _files.ConfirmAsync(
                    "确认合并恢复",
                    summary + "\n\n确认合并到本机？不会覆盖已有数据。",
                    "合并恢复",
                    "取消"))
            {
                SetStatus("已取消恢复", StatusKind.Info);
                return;
            }

            // 按外键依赖顺序写入：密钥 → 产品方案 & 客户 → 台账批次与明细
            foreach (var key in merge.Merged.Keys)
            {
                await _keyRepository.UpsertAsync(key);
            }

            foreach (var profile in merge.Merged.ProductProfiles)
            {
                await _profileRepository.UpsertAsync(profile);
            }

            foreach (var customer in merge.Merged.Customers)
            {
                await _customerRepository.UpsertAsync(customer);
            }

            if (merge.Merged.Batches.Count > 0 || merge.Merged.Records.Count > 0)
            {
                await _ledgerRepository.MergeAllAsync(merge.Merged.Batches, merge.Merged.Records);
            }

            _workspace.NotifyDataChanged();
            SetStatus($"合并恢复完成（变更 {merge.TotalChanges} 项）", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("恢复失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreLegacyV1Async(RemoteBackupItem item, KeyBackupDocument? legacyDoc)
    {
        if (legacyDoc == null)
        {
            SetStatus("旧版备份文件解析失败", StatusKind.Error);
            return;
        }

        var current = await _keyStore.LoadAsync();
        var merge = KeyBackupMerger.Merge(current, legacyDoc.Records);
        var summary =
            $"旧版密钥备份：{item.FileName}\n" +
            $"来源：{DisplaySource(legacyDoc.Source)}\n" +
            $"新增 {merge.Added} 条，跳过 {merge.Skipped} 条相同，改名 {merge.Renamed} 条。";
        if (merge.RenamedDetails.Count > 0)
        {
            summary += "\n\n改名明细：\n" + string.Join("\n", merge.RenamedDetails.Take(10));
        }

        if (merge.Added == 0)
        {
            SetStatus("没有可导入的新密钥", StatusKind.Info);
            await _files.ShowAlertAsync("恢复备份", summary + "\n\n未修改本机密钥。");
            return;
        }

        if (!await _files.ConfirmAsync(
                "恢复旧版密钥备份",
                summary + "\n\n确认合并到本机？不会覆盖已有记录。",
                "合并导入",
                "取消"))
        {
            SetStatus("已取消恢复", StatusKind.Info);
            return;
        }

        await _keyStore.SaveAsync(merge.Records);
        _workspace.NotifyDataChanged();
        SetStatus($"已合并恢复，新增 {merge.Added} 条密钥", StatusKind.Success);
    }

    private async Task<WorkspaceSnapshot> LoadLocalSnapshotAsync(bool includeLedger)
    {
        var keys = (await _keyRepository.LoadAllAsync(includeDeleted: true)).ToList();
        var profiles = (await _profileRepository.LoadAllAsync(includeDeleted: true)).ToList();
        var customers = (await _customerRepository.LoadAllAsync(includeDeleted: true)).ToList();
        var batches = includeLedger
            ? (await _ledgerRepository.LoadBatchesAsync(includeDeleted: true)).ToList()
            : new List<IssuanceBatch>();
        var records = includeLedger
            ? (await _ledgerRepository.LoadRecordsAsync(new LedgerQuery(IncludeDeleted: true))).ToList()
            : new List<IssuanceRecord>();

        return new WorkspaceSnapshot
        {
            Keys = keys,
            ProductProfiles = profiles,
            Customers = customers,
            Batches = batches,
            Records = records
        };
    }

    private void RefreshVisibleBackups()
    {
        RemoteBackups.Clear();
        foreach (var item in _allBackups.Take(_visibleBackupCount))
        {
            RemoteBackups.Add(item);
        }
    }

    private string BuildBackupCountText()
        => _allBackups.Count == 0
            ? string.Empty
            : _visibleBackupCount < _allBackups.Count
                ? $"共 {_allBackups.Count} 个云端备份，已显示最新 {_visibleBackupCount} 个"
                : $"共 {_allBackups.Count} 个云端备份";

    private async Task LoadSettingsAsync()
    {
        var settings = await _settingsStore.LoadAsync();
        _loadingSettings = true;
        try
        {
            WebDavServerUrl = settings.ServerUrl;
            WebDavBackupFolder = settings.BackupFolder ?? string.Empty;
            WebDavUserName = settings.UserName;
            WebDavPassword = settings.Password;
            WebDavAutoBackup = settings.AutoBackupEnabled;
            IncludeLedgerInBackup = settings.IncludeLedgerInBackup;
            EncryptBackup = settings.EncryptBackup;
            BackupPassphrase = settings.BackupPassphrase ?? string.Empty;
            MaxRetainedBackupsText = Math.Max(0, settings.MaxRetainedBackups).ToString(CultureInfo.InvariantCulture);
            _lastBackupUtc = settings.LastBackupUtc;
            _lastBackupFileName = settings.LastBackupFileName;
            UpdateLastBackupText();
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private WebDavSettings BuildSettings()
    {
        var maxRetained = int.TryParse((MaxRetainedBackupsText ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && parsed >= 0
            ? parsed
            : 30;

        return new WebDavSettings
        {
            ServerUrl = (WebDavServerUrl ?? string.Empty).Trim(),
            BackupFolder = (WebDavBackupFolder ?? string.Empty).Trim(),
            UserName = (WebDavUserName ?? string.Empty).Trim(),
            Password = WebDavPassword ?? string.Empty,
            AutoBackupEnabled = WebDavAutoBackup,
            IncludeLedgerInBackup = IncludeLedgerInBackup,
            EncryptBackup = EncryptBackup,
            BackupPassphrase = BackupPassphrase ?? string.Empty,
            MaxRetainedBackups = maxRetained,
            LastBackupUtc = _lastBackupUtc,
            LastBackupFileName = _lastBackupFileName,
        };
    }

    private void ScheduleSettingsSave()
    {
        if (_loadingSettings || _disposed)
        {
            return;
        }

        _pendingSettings = BuildSettings();
        SettingsSavedHint = "正在保存配置…";
        _settingsSaveTimer ??= new Timer(
            _ => _ = SaveSettingsFromTimerAsync(),
            null,
            Timeout.Infinite,
            Timeout.Infinite);
        _settingsSaveTimer.Change(500, Timeout.Infinite);
    }

    private async Task SaveSettingsFromTimerAsync()
    {
        var snapshot = Interlocked.Exchange(ref _pendingSettings, null);
        if (snapshot == null)
        {
            return;
        }

        try
        {
            await _settingsStore.SaveAsync(snapshot);
            MainThread.BeginInvokeOnMainThread(() => SettingsSavedHint = "✓ 已保存");
        }
        catch (Exception ex)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                SettingsSavedHint = "⚠ 配置保存失败";
                SetStatus("自动保存 WebDAV 配置失败：" + ex.Message, StatusKind.Error);
            });
        }
    }

    public async Task FlushPendingSaveAsync()
    {
        _settingsSaveTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        var snapshot = Interlocked.Exchange(ref _pendingSettings, null);
        if (snapshot == null)
        {
            return;
        }

        try
        {
            await _settingsStore.SaveAsync(snapshot);
            SettingsSavedHint = "✓ 配置已保存";
        }
        catch (Exception ex)
        {
            SettingsSavedHint = "⚠ 配置保存失败";
            SetStatus("保存 WebDAV 配置失败：" + ex.Message, StatusKind.Error);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settingsSaveTimer?.Dispose();
        _settingsSaveTimer = null;
    }

    private async Task RememberBackupAsync(string? fileName)
    {
        _lastBackupUtc = DateTimeOffset.UtcNow;
        _lastBackupFileName = fileName;
        try
        {
            await _settingsStore.SaveAsync(BuildSettings());
        }
        catch
        {
            // 备份已成功上传，本地元数据写回失败仅保留内存展示。
        }

        UpdateLastBackupText();
    }

    private void UpdateLastBackupText()
    {
        LastBackupText = _lastBackupUtc is { } time
            ? $"上次备份：{time.ToLocalTime():yyyy-MM-dd HH:mm:ss}"
              + (string.IsNullOrEmpty(_lastBackupFileName) ? string.Empty : $"（{_lastBackupFileName}）")
            : "尚未备份。";
    }

    private static string DisplaySource(string? source)
        => source switch
        {
            "android" => "Android",
            "windows" => "Windows",
            _ => "未知",
        };
}
