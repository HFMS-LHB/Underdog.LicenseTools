using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

public interface IKeyStore
{
    Task<IReadOnlyList<KeyRecord>> LoadAsync();

    Task SaveAsync(IReadOnlyList<KeyRecord> records);

    Task UpsertAsync(KeyRecord record);

    Task DeleteAsync(Guid id);
}
