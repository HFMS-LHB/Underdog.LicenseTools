using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Storage;

public interface IKeyRepository
{
    Task<IReadOnlyList<KeyRecord>> LoadAllAsync(bool includeDeleted = false, CancellationToken cancellationToken = default);

    Task<KeyRecord?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task UpsertAsync(KeyRecord record, CancellationToken cancellationToken = default);

    /// <summary>
    /// 原子同步整批密钥（保留活跃集，将不在集合中的旧记录标记为软删除），兼容批量合并恢复场景。
    /// </summary>
    Task SaveAllAsync(IReadOnlyList<KeyRecord> records, CancellationToken cancellationToken = default);

    Task SoftDeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
