namespace Underdog.LicenseGenerator.Core.Storage;

public interface IPreferenceStore
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task SetAsync(string key, string? value, CancellationToken cancellationToken = default);
}

public static class PreferenceKeys
{
    public const string LegacyV31Migrated = "legacy_v31_migrated";
    public const string LastProductProfileId = "last_product_profile_id";
    public const string LastCustomerId = "last_customer_id";
    public const string LastActiveKeyId = "last_active_key_id";
    public const string LastScope = "last_scope";
    public const string LedgerExpiringDaysThreshold = "ledger_expiring_days_threshold";
}
