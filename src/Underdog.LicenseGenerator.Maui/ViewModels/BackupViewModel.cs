using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Maui.Graphics;

using Underdog.LicenseGenerator.Maui.Models;
using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class BackupViewModel : ViewModelBase
{
    private readonly IWebDavBackupService _backup;
    private readonly IWebDavSettingsStore _settingsStore;
    private readonly IKeyStore _keyStore;
    private readonly IFileService _files;
    private readonly List<RemoteBackupItem> _allBackups = new();

    private const int BackupPageSize = 8;

    private bool _initialized;
    private bool _loadingSettings;
    private int _visibleBackupCount;
    private Timer? _settingsSaveTimer;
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
        WebDavUserName = string.Empty;
        WebDavPassword = string.Empty;
        StatusMessage = string.Empty;
        StatusColor = Colors.Gray;
        LastBackupText = "尚未备份。";
        EmptyListText = "点击“刷新”获取云端备份列表。";
        BackupCountText = string.Empty;
        RemoteBackups = new ObservableCollection<RemoteBackupItem>();
    }

    public ObservableCollection<RemoteBackupItem> RemoteBackups { get; }

    [ObservableProperty]
    public partial string WebDavServerUrl { get; set; }

    [ObservableProperty]
    public partial string WebDavUserName { get; set; }

    [ObservableProperty]
    public partial string WebDavPassword { get; set; }

    [ObservableProperty]
    public partial bool WebDavAutoBackup { get; set; }

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    public partial string LastBackupText { get; set; }

    [ObservableProperty]
    public partial string EmptyListText { get; set; }

    [ObservableProperty]
    public partial string BackupCountText { get; set; }

    public bool HasMoreBackups => _visibleBackupCount < _allBackups.Count;

    public string BackupSourceText => "当前设备来源：" + WebDavBackupService.PlatformName;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsBusy))
        {
            OnPropertyChanged(nameof(IsNotBusy));
        }
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await LoadSettingsAsync();
        if (WebDavBackupService.IsConfigured(BuildSettings()))
        {
            await RefreshBackupsAsync();
        }
    }

    partial void OnWebDavServerUrlChanged(string value) => ScheduleSettingsSave();

    partial void OnWebDavUserNameChanged(string value) => ScheduleSettingsSave();

    partial void OnWebDavPasswordChanged(string value) => ScheduleSettingsSave();

    partial void OnWebDavAutoBackupChanged(bool value) => ScheduleSettingsSave();

    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        var settings = BuildSettings();
        if (!WebDavBackupService.IsConfigured(settings))
        {
            SetStatus("请先填写 WebDAV 地址。", StatusKind.Warning);
            return;
        }

        await _settingsStore.SaveAsync(settings);

        IsBusy = true;
        SetStatus("正在测试连接…", StatusKind.Info);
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

        await _settingsStore.SaveAsync(settings);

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
        SetStatus("正在备份…", StatusKind.Info);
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
            EmptyListText = "填写 WebDAV 地址并保存后即可查看云端备份。";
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
            EmptyListText = _allBackups.Count == 0 ? "云端还没有备份文件。" : string.Empty;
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
            SetStatus("正在下载 " + item.FileName + "…", StatusKind.Info);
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
                summary += "\n\n重命名：\n" + string.Join("\n", merge.RenamedDetails.Take(10));
            }

            if (merge.Added == 0)
            {
                SetStatus("没有需要导入的新记录。", StatusKind.Warning);
                await _files.ShowAlertAsync("恢复备份", summary + "\n\n未修改本机密钥。");
                return;
            }

            if (!await _files.ConfirmAsync(
                    "恢复备份",
                    summary + "\n\n是否合并到本机密钥？（不会覆盖已有记录）",
                    "合并",
                    "取消"))
            {
                SetStatus("已取消恢复。", StatusKind.Info);
                return;
            }

            await _keyStore.SaveAsync(merge.Records);
            SetStatus($"已从 {item.FileName} 恢复：新增 {merge.Added} 条。", StatusKind.Success);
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
                ? $"共 {_allBackups.Count} 个备份，已显示最新 {_visibleBackupCount} 个"
                : $"共 {_allBackups.Count} 个备份";

    private async Task LoadSettingsAsync()
    {
        var settings = await _settingsStore.LoadAsync();
        _loadingSettings = true;
        try
        {
            WebDavServerUrl = settings.ServerUrl;
            WebDavUserName = settings.UserName;
            WebDavPassword = settings.Password;
            WebDavAutoBackup = settings.AutoBackupEnabled;
            _lastBackupUtc = settings.LastBackupUtc;
            _lastBackupFileName = settings.LastBackupFileName;
            UpdateLastBackupText();
            SetStatus(
                WebDavBackupService.IsConfigured(settings)
                    ? "已加载 WebDAV 设置。"
                    : "填写 WebDAV 地址后即可备份/恢复。",
                StatusKind.Info);
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private WebDavSettings BuildSettings() => new()
    {
        ServerUrl = WebDavServerUrl.Trim(),
        UserName = WebDavUserName.Trim(),
        Password = WebDavPassword,
        AutoBackupEnabled = WebDavAutoBackup,
        LastBackupUtc = _lastBackupUtc,
        LastBackupFileName = _lastBackupFileName,
    };

    private void ScheduleSettingsSave()
    {
        if (_loadingSettings)
        {
            return;
        }

        _settingsSaveTimer ??= new Timer(
            _ => _ = _settingsStore.SaveAsync(BuildSettings()),
            null,
            Timeout.Infinite,
            Timeout.Infinite);
        _settingsSaveTimer.Change(500, Timeout.Infinite);
    }

    private async Task RememberBackupAsync(string? fileName)
    {
        _lastBackupUtc = DateTimeOffset.UtcNow;
        _lastBackupFileName = fileName;
        await _settingsStore.SaveAsync(BuildSettings());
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
