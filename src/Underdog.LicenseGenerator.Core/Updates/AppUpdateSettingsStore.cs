using System.Text.Json;

namespace Underdog.LicenseGenerator.Core.Updates;

public interface IAppUpdateSettingsStore
{
    Task<AppUpdateSettings> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(AppUpdateSettings settings, CancellationToken cancellationToken = default);
}

/// <summary>
/// 应用更新本机设置存储（应用私有目录 update-settings.json，不参与 WebDAV 跨端同步）。
/// </summary>
public sealed class AppUpdateSettingsStore : IAppUpdateSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AppUpdateSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _path = filePath;
    }

    public async Task<AppUpdateSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path))
            {
                return new AppUpdateSettings();
            }

            await using var stream = File.OpenRead(_path);
            var loaded = await JsonSerializer.DeserializeAsync<AppUpdateSettings>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            return loaded ?? new AppUpdateSettings();
        }
        catch (Exception)
        {
            // 配置损坏时回退默认值，不影响页面打开。
            return new AppUpdateSettings();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppUpdateSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var tempPath = _path + ".tmp";
            await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, _path, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }
}
