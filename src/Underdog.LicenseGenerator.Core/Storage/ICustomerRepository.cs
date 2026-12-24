using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Storage;

public interface ICustomerRepository
{
    Task<IReadOnlyList<CustomerRecord>> LoadAllAsync(bool includeDeleted = false, CancellationToken cancellationToken = default);

    Task<CustomerRecord?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task UpsertAsync(CustomerRecord customer, CancellationToken cancellationToken = default);

    Task SaveAllAsync(IReadOnlyList<CustomerRecord> customers, CancellationToken cancellationToken = default);

    Task SoftDeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
