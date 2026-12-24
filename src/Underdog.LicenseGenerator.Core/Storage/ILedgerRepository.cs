using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Storage;

public sealed record LedgerQuery(
    string? SearchText = null,
    string? ProductCode = null,
    Guid? CustomerId = null,
    string? Scope = null,
    bool IncludeDeleted = false);

public interface ILedgerRepository
{
    Task RecordIssuanceAsync(
        IssuanceBatch? batch,
        IReadOnlyList<IssuanceRecord> records,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IssuanceRecord>> LoadRecordsAsync(
        LedgerQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IssuanceBatch>> LoadBatchesAsync(
        bool includeDeleted = false,
        CancellationToken cancellationToken = default);

    Task SoftDeleteRecordAsync(Guid recordId, CancellationToken cancellationToken = default);

    Task SoftDeleteBatchAsync(Guid batchId, CancellationToken cancellationToken = default);

    /// <summary>原子幂等合并批次与明细（按 Batch.Id / Record.LicenseId 合并），供 WebDAV v2 恢复使用。</summary>
    Task MergeAllAsync(
        IReadOnlyList<IssuanceBatch> batches,
        IReadOnlyList<IssuanceRecord> records,
        CancellationToken cancellationToken = default);
}
