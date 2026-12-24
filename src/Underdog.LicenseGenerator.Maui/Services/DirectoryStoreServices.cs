using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Storage;

namespace Underdog.LicenseGenerator.Maui.Services;

public interface IProductProfileStore
{
    Task<IReadOnlyList<ProductProfile>> LoadAsync();

    Task UpsertAsync(ProductProfile profile);

    Task SaveAllAsync(IReadOnlyList<ProductProfile> profiles);

    Task DeleteAsync(Guid id);
}

public interface ICustomerStore
{
    Task<IReadOnlyList<CustomerRecord>> LoadAsync();

    Task UpsertAsync(CustomerRecord customer);

    Task SaveAllAsync(IReadOnlyList<CustomerRecord> customers);

    Task DeleteAsync(Guid id);
}

public sealed class ProductProfileStoreService : IProductProfileStore
{
    private readonly WorkspaceInitializer _initializer;
    private readonly IProductProfileRepository _repository;

    public ProductProfileStoreService(WorkspaceInitializer initializer, IProductProfileRepository repository)
    {
        _initializer = initializer;
        _repository = repository;
    }

    public async Task<IReadOnlyList<ProductProfile>> LoadAsync()
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        return await _repository.LoadAllAsync(includeDeleted: false).ConfigureAwait(false);
    }

    public async Task UpsertAsync(ProductProfile profile)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.UpsertAsync(profile).ConfigureAwait(false);
    }

    public async Task SaveAllAsync(IReadOnlyList<ProductProfile> profiles)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.SaveAllAsync(profiles).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.SoftDeleteAsync(id).ConfigureAwait(false);
    }
}

public sealed class CustomerStoreService : ICustomerStore
{
    private readonly WorkspaceInitializer _initializer;
    private readonly ICustomerRepository _repository;

    public CustomerStoreService(WorkspaceInitializer initializer, ICustomerRepository repository)
    {
        _initializer = initializer;
        _repository = repository;
    }

    public async Task<IReadOnlyList<CustomerRecord>> LoadAsync()
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        return await _repository.LoadAllAsync(includeDeleted: false).ConfigureAwait(false);
    }

    public async Task UpsertAsync(CustomerRecord customer)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.UpsertAsync(customer).ConfigureAwait(false);
    }

    public async Task SaveAllAsync(IReadOnlyList<CustomerRecord> customers)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.SaveAllAsync(customers).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id)
    {
        await _initializer.EnsureInitializedAsync().ConfigureAwait(false);
        await _repository.SoftDeleteAsync(id).ConfigureAwait(false);
    }
}
