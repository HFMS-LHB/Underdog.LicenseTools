using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Storage;

namespace Underdog.LicenseGenerator.Maui.Services;

public interface ILedgerStore
{
    Task RecordIssuanceAsync(IssuanceBatch? batch, IReadOnlyList<IssuanceRecord> records);

    Task<IReadOnlyList<IssuanceRecord>> LoadRecordsAsync(LedgerQuery? query = null);

    Task<IReadOnlyList<IssuanceBatch>> LoadBatchesAsync(bool includeDeleted = false);

    Task DeleteRecordAsync(Guid recordId);

    Task DeleteBatchAsync(Guid batchId);

    Task MergeAllAsync(IReadOnlyList<IssuanceBatch> batches, IReadOnlyList<IssuanceRecord> records);
}

public sealed class LedgerStoreService : ILedgerStore
{
    private readonly WorkspaceInitializer _initializer;
    private readonly ILedgerRepository _repository;

    public LedgerStoreService(WorkspaceInitializer initializer, ILedgerRepository repository)
    {
        _initializer = initializer;
        _repository = repository;
    }

    public async Task RecordIssuanceAsync(IssuanceBatch? batch, IReadOnlyList<IssuanceRecord> records)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.RecordIssuanceAsync(batch, records).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<IssuanceRecord>> LoadRecordsAsync(LedgerQuery? query = null)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        return await _repository.LoadRecordsAsync(query).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<IssuanceBatch>> LoadBatchesAsync(bool includeDeleted = false)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        return await _repository.LoadBatchesAsync(includeDeleted).ConfigureAwait(false);
    }

    public async Task DeleteRecordAsync(Guid recordId)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.SoftDeleteRecordAsync(recordId).ConfigureAwait(false);
    }

    public async Task DeleteBatchAsync(Guid batchId)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.SoftDeleteBatchAsync(batchId).ConfigureAwait(false);
    }

    public async Task MergeAllAsync(IReadOnlyList<IssuanceBatch> batches, IReadOnlyList<IssuanceRecord> records)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.MergeAllAsync(batches, records).ConfigureAwait(false);
    }
}
