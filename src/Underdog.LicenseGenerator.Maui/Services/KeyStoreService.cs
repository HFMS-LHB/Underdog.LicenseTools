using System.Text.Json;

using Underdog.LicenseGenerator.Maui.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

/// <summary>
/// 密钥记录存储：应用私有目录下的 keys.json。
/// 当前按临时方案明文保存私钥，正式使用前应改为加密存储 / Android Keystore。
/// </summary>
public sealed class KeyStoreService : IKeyStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _path;

    public KeyStoreService()
        : this(Path.Combine(FileSystem.AppDataDirectory, "keys.json"))
    {
    }

    internal KeyStoreService(string path)
    {
        _path = path;
    }

    public async Task<IReadOnlyList<KeyRecord>> LoadAsync()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return Array.Empty<KeyRecord>();
            }

            await using var stream = File.OpenRead(_path);
            return await JsonSerializer.DeserializeAsync<List<KeyRecord>>(stream, JsonOptions)
                ?? new List<KeyRecord>();
        }
        catch (Exception)
        {
            // 文件损坏/权限问题时返回空列表，避免页面启动失败。
            return Array.Empty<KeyRecord>();
        }
    }

    public async Task SaveAsync(IReadOnlyList<KeyRecord> records)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var stream = File.Create(_path);
        await JsonSerializer.SerializeAsync(stream, records, JsonOptions);
    }
}
