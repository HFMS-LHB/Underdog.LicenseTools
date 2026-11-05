using Underdog.LicenseGenerator.Maui.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

public interface IKeyStore
{
    Task<IReadOnlyList<KeyRecord>> LoadAsync();

    Task SaveAsync(IReadOnlyList<KeyRecord> records);
}
