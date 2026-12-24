using System.Text.Json;

using Underdog.LicenseGenerator.Core.Security;
using Underdog.LicenseGenerator.Maui.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

public interface IWebDavSettingsStore
{
    Task<WebDavSettings> LoadAsync();

    Task SaveAsync(WebDavSettings settings);
}

/// <summary>
/// WebDAV 配置存储：应用私有目录下的 webdav.json。
/// 密码落盘时通过 <see cref="ISecretProtector"/> 透明加密，原子写入，保存失败显式抛给调用方提示。
/// </summary>
public sealed class WebDavSettingsStore : IWebDavSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _path;
    private readonly ISecretProtector _protector;
    private readonly WorkspaceInitializer? _initializer;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WebDavSettingsStore(ISecretProtector protector, WorkspaceInitializer initializer)
        : this(Path.Combine(FileSystem.AppDataDirectory, "webdav.json"), protector, initializer)
    {
    }

    internal WebDavSettingsStore(string path, ISecretProtector protector, WorkspaceInitializer? initializer = null)
    {
        _path = path;
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _initializer = initializer;
    }

    public async Task<WebDavSettings> LoadAsync()
    {
        if (_initializer != null)
        {
            await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path))
            {
                return new WebDavSettings();
            }

            WebDavSettings? loaded;
            await using (var stream = File.OpenRead(_path))
            {
                loaded = await JsonSerializer.DeserializeAsync<WebDavSettings>(stream, JsonOptions)
                    .ConfigureAwait(false);
            }

            if (loaded == null)
            {
                return new WebDavSettings();
            }

            var storedPassword = loaded.Password ?? string.Empty;
            var storedPassphrase = loaded.BackupPassphrase ?? string.Empty;
            var needsEncryptionUpgrade =
                (!string.IsNullOrEmpty(storedPassword) && !_protector.IsProtected(storedPassword))
                || (!string.IsNullOrEmpty(storedPassphrase) && !_protector.IsProtected(storedPassphrase));

            loaded.Password = string.IsNullOrEmpty(storedPassword)
                ? string.Empty
                : _protector.Unprotect(storedPassword);
            loaded.BackupPassphrase = string.IsNullOrEmpty(storedPassphrase)
                ? string.Empty
                : _protector.Unprotect(storedPassphrase);

            if (needsEncryptionUpgrade)
            {
                // 首次读取到旧版明文凭据时，透明升级为密文写回磁盘。
                await WriteEncryptedCoreAsync(loaded).ConfigureAwait(false);
            }

            return loaded;
        }
        catch (Exception)
        {
            // 配置文件损坏时退回默认值，避免页面无法打开。
            return new WebDavSettings();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(WebDavSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (_initializer != null)
        {
            await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await WriteEncryptedCoreAsync(settings).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WriteEncryptedCoreAsync(WebDavSettings settings)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var toPersist = new WebDavSettings
        {
            ServerUrl = settings.ServerUrl,
            BackupFolder = settings.BackupFolder,
            UserName = settings.UserName,
            Password = string.IsNullOrEmpty(settings.Password)
                ? string.Empty
                : _protector.Protect(settings.Password),
            AutoBackupEnabled = settings.AutoBackupEnabled,
            IncludeLedgerInBackup = settings.IncludeLedgerInBackup,
            EncryptBackup = settings.EncryptBackup,
            BackupPassphrase = string.IsNullOrEmpty(settings.BackupPassphrase)
                ? string.Empty
                : _protector.Protect(settings.BackupPassphrase),
            MaxRetainedBackups = Math.Max(0, settings.MaxRetainedBackups),
            LastBackupUtc = settings.LastBackupUtc,
            LastBackupFileName = settings.LastBackupFileName,
        };

        var json = JsonSerializer.Serialize(toPersist, JsonOptions);
        var tempPath = _path + ".tmp";
        await File.WriteAllTextAsync(tempPath, json).ConfigureAwait(false);
        File.Move(tempPath, _path, overwrite: true);
    }
}
