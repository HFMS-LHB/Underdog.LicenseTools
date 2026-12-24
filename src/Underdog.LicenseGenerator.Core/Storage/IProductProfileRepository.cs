using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Storage;

public interface IProductProfileRepository
{
    Task<IReadOnlyList<ProductProfile>> LoadAllAsync(bool includeDeleted = false, CancellationToken cancellationToken = default);

    Task<ProductProfile?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task UpsertAsync(ProductProfile profile, CancellationToken cancellationToken = default);

    Task SaveAllAsync(IReadOnlyList<ProductProfile> profiles, CancellationToken cancellationToken = default);

    Task SoftDeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
