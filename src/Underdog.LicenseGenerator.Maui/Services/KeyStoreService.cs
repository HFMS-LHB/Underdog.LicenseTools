using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Storage;

namespace Underdog.LicenseGenerator.Maui.Services;

/// <summary>
/// MAUI 密钥存储门面：底层统一委托给加密 SQLite 仓储，并在首次访问前自动执行旧版数据迁移。
/// </summary>
public sealed class KeyStoreService : IKeyStore
{
    private readonly WorkspaceInitializer _initializer;
    private readonly IKeyRepository _repository;

    public KeyStoreService(WorkspaceInitializer initializer, IKeyRepository repository)
    {
        _initializer = initializer;
        _repository = repository;
    }

    public async Task<IReadOnlyList<KeyRecord>> LoadAsync()
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        return await _repository.LoadAllAsync(includeDeleted: false).ConfigureAwait(false);
    }

    public async Task SaveAsync(IReadOnlyList<KeyRecord> records)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.SaveAllAsync(records).ConfigureAwait(false);
    }

    public async Task UpsertAsync(KeyRecord record)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.UpsertAsync(record).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.SoftDeleteAsync(id).ConfigureAwait(false);
    }
}
