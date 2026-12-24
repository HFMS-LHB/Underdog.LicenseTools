using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Maui.Models;
using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class BackupViewModel : ViewModelBase, IDisposable
{
    private readonly IWebDavBackupService _backup;
    private readonly IWebDavSettingsStore _settingsStore;
    private readonly IKeyStore _keyStore;
    private readonly IFileService _files;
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
        IWebDavBackupService backup,
        IWebDavSettingsStore settingsStore,
        IKeyStore keyStore,
        IFileService files)
    {
        _backup = backup;
        _settingsStore = settingsStore;
        _keyStore = keyStore;
        _files = files;

        WebDavServerUrl = string.Empty;
        WebDavBackupFolder = string.Empty;
        WebDavUserName = string.Empty;
        WebDavPassword = string.Empty;
        IsPasswordHidden = true;
        SettingsSavedHint = string.Empty;
        LastBackupText = "尚未备份。";
        EmptyListText = "填写 WebDAV 地址后点击“刷新”获取云端备份列表。";
        BackupCountText = string.Empty;
        RemoteBackups = new ObservableCollection<RemoteBackupItem>();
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
    [NotifyPropertyChangedFor(nameof(PasswordToggleText))]
    public partial bool IsPasswordHidden { get; set; }

    public string PasswordToggleText => IsPasswordHidden ? "显示" : "隐藏";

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

    [RelayCommand]
    private void TogglePasswordVisibility()
    {
        IsPasswordHidden = !IsPasswordHidden;
    }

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

        IReadOnlyList<KeyRecord> records;
        try
        {
            records = await _keyStore.LoadAsync();
        }
        catch (Exception ex)
        {
            SetStatus("读取密钥失败：" + ex.Message, StatusKind.Error);
            return;
        }

        if (records.Count == 0)
        {
            SetStatus("当前没有可备份的密钥记录。", StatusKind.Warning);
            return;
        }

        IsBusy = true;
        SetStatus("正在上传密钥备份…", StatusKind.Info, autoDismiss: false);
        WebDavBackupResult? result = null;
        try
        {
            result = await _backup.BackupAsync(settings, records);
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
            EmptyListText = "填写 WebDAV 地址后即可查看云端备份。";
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
            var download = await _backup.DownloadBackupAsync(settings, item.Entry);
            if (!download.Success || download.Document == null)
            {
                SetStatus(download.Message, StatusKind.Error);
                return;
            }

            var current = await _keyStore.LoadAsync();
            var merge = KeyBackupMerger.Merge(current, download.Document.Records);
            var summary =
                $"备份：{item.FileName}\n" +
                $"来源：{DisplaySource(download.Document.Source)}\n" +
                $"新增 {merge.Added} 条，跳过 {merge.Skipped} 条完全相同记录，重命名 {merge.Renamed} 条同名但内容不同的记录。";
            if (merge.RenamedDetails.Count > 0)
            {
                summary += "\n\n重命名明细：\n" + string.Join("\n", merge.RenamedDetails.Take(10));
            }

            if (merge.Added == 0)
            {
                SetStatus("没有需要导入的新记录，本机密钥未改动。", StatusKind.Info);
                await _files.ShowAlertAsync("恢复备份", summary + "\n\n未修改本机密钥。");
                return;
            }

            if (!await _files.ConfirmAsync(
                    "恢复备份",
                    summary + "\n\n是否合并到本机密钥？（不会覆盖已有记录）",
                    "合并导入",
                    "取消"))
            {
                SetStatus("已取消恢复。", StatusKind.Info);
                return;
            }

            await _keyStore.SaveAsync(merge.Records);
            SetStatus($"已从 {item.FileName} 合并恢复：新增 {merge.Added} 条记录。", StatusKind.Success);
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
            _lastBackupUtc = settings.LastBackupUtc;
            _lastBackupFileName = settings.LastBackupFileName;
            UpdateLastBackupText();
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private WebDavSettings BuildSettings() => new()
    {
        ServerUrl = WebDavServerUrl.Trim(),
        BackupFolder = WebDavBackupFolder.Trim(),
        UserName = WebDavUserName.Trim(),
        Password = WebDavPassword,
        AutoBackupEnabled = WebDavAutoBackup,
        LastBackupUtc = _lastBackupUtc,
        LastBackupFileName = _lastBackupFileName,
    };

    private void ScheduleSettingsSave()
    {
        if (_loadingSettings || _disposed)
        {
            return;
        }

        // 在 UI 线程立即捕获不可变配置快照，避免后台定时器线程并发读取可观察属性。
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
            MainThread.BeginInvokeOnMainThread(() => SettingsSavedHint = "✓ 配置已自动保存（密码已加密）");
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
