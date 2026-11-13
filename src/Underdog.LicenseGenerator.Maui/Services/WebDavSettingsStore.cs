using System.Text.Json;

using Underdog.LicenseGenerator.Maui.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

public interface IWebDavSettingsStore
{
    Task<WebDavSettings> LoadAsync();

    Task SaveAsync(WebDavSettings settings);
}

/// <summary>
/// WebDAV 配置存储：应用私有目录下的 webdav.json。
/// </summary>
public sealed class WebDavSettingsStore : IWebDavSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WebDavSettingsStore()
        : this(Path.Combine(FileSystem.AppDataDirectory, "webdav.json"))
    {
    }

    internal WebDavSettingsStore(string path)
    {
        _path = path;
    }

    public async Task<WebDavSettings> LoadAsync()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new WebDavSettings();
            }

            await using var stream = File.OpenRead(_path);
            return await JsonSerializer.DeserializeAsync<WebDavSettings>(stream, JsonOptions)
                ?? new WebDavSettings();
        }
        catch (Exception)
        {
            // 配置损坏时退回默认值，避免页面启动失败。
            return new WebDavSettings();
        }
    }

    public async Task SaveAsync(WebDavSettings settings)
    {
        await _gate.WaitAsync();
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            await File.WriteAllTextAsync(_path, json);
        }
        // 保存失败由调用方按需提示；这里不抛到 UI 线程外面。
        catch (Exception)
        {
        }
        finally
        {
            _gate.Release();
        }
    }
}
