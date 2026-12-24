using System.Text.Json;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;

namespace Underdog.LicenseGenerator.Core.Storage;

public sealed record LegacyMigrationSummary(
    bool Performed,
    int MigratedKeyRecords,
    bool MigratedStandalonePem,
    IReadOnlyList<string> Warnings);

/// <summary>
/// v3.1 → v3.2 一次性平滑迁移器：
/// 将旧版明文 <c>keys.json</c> 及签发页孤立的 <c>private_key_pkcs8.pem</c> / <c>public_key.pem</c>
/// 统一导入加密 SQLite 密钥库，并将源文件备份为 <c>*.migrated.bak</c>。
/// </summary>
public sealed class LegacyDataMigrator
{
    public const string LegacyKeysFileName = "keys.json";
    public const string LegacyPrivatePemFileName = "private_key_pkcs8.pem";
    public const string LegacyPublicPemFileName = "public_key.pem";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _appDataDirectory;
    private readonly IKeyRepository _keyRepository;
    private readonly IPreferenceStore _preferences;

    public LegacyDataMigrator(
        string appDataDirectory,
        IKeyRepository keyRepository,
        IPreferenceStore preferences)
    {
        _appDataDirectory = appDataDirectory ?? throw new ArgumentNullException(nameof(appDataDirectory));
        _keyRepository = keyRepository ?? throw new ArgumentNullException(nameof(keyRepository));
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
    }

    public async Task<LegacyMigrationSummary> MigrateIfNeededAsync(CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var keysPath = Path.Combine(_appDataDirectory, LegacyKeysFileName);
        var privPath = Path.Combine(_appDataDirectory, LegacyPrivatePemFileName);
        var pubPath = Path.Combine(_appDataDirectory, LegacyPublicPemFileName);

        var alreadyDone = string.Equals(
            await _preferences.GetAsync(PreferenceKeys.LegacyV31Migrated, cancellationToken).ConfigureAwait(false),
            "1",
            StringComparison.Ordinal);

        if (alreadyDone && !File.Exists(keysPath) && !File.Exists(privPath) && !File.Exists(pubPath))
        {
            return new LegacyMigrationSummary(false, 0, false, warnings);
        }

        var existing = (await _keyRepository.LoadAllAsync(includeDeleted: false, cancellationToken).ConfigureAwait(false)).ToList();
        var migratedKeys = 0;
        var migratedStandalone = false;

        // 1. 迁移旧 keys.json
        if (File.Exists(keysPath))
        {
            try
            {
                List<KeyRecord>? legacyRecords;
                await using (var stream = File.OpenRead(keysPath))
                {
                    legacyRecords = await JsonSerializer.DeserializeAsync<List<KeyRecord>>(stream, JsonOptions, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (legacyRecords != null)
                {
                    foreach (var record in legacyRecords)
                    {
                        if (record == null)
                        {
                            continue;
                        }

                        var priv = NormalizePem(record.PrivateKey);
                        var pub = NormalizePem(record.PublicKey);
                        if (string.IsNullOrEmpty(priv) && string.IsNullOrEmpty(pub))
                        {
                            continue;
                        }

                        if (string.IsNullOrEmpty(pub) && RsaKeyValidator.ValidatePrivateKeyPem(priv).IsValid)
                        {
                            pub = RsaKeyValidator.DerivePublicKeyPem(priv);
                        }

                        if (existing.Any(e => e.Id == record.Id || IsSameKeyContent(e, priv, pub)))
                        {
                            continue;
                        }

                        var name = EnsureUniqueName(
                            string.IsNullOrWhiteSpace(record.Name) ? "历史迁移密钥" : record.Name.Trim(),
                            existing);

                        var now = DateTimeOffset.UtcNow;
                        var migrated = new KeyRecord
                        {
                            Id = record.Id == Guid.Empty ? Guid.NewGuid() : record.Id,
                            Name = name,
                            PrivateKey = priv,
                            PublicKey = pub,
                            PublicKeyFingerprint = RsaKeyValidator.ComputePublicKeyFingerprint(!string.IsNullOrEmpty(pub) ? pub : priv),
                            Notes = record.Notes ?? string.Empty,
                            CreatedAtUtc = record.CreatedAtUtc == default ? now : record.CreatedAtUtc,
                            UpdatedAtUtc = now,
                            IsDeleted = false
                        };

                        await _keyRepository.UpsertAsync(migrated, cancellationToken).ConfigureAwait(false);
                        existing.Add(migrated);
                        migratedKeys++;
                    }
                }

                BackupLegacyFile(keysPath);
            }
            catch (Exception ex)
            {
                warnings.Add($"旧版 keys.json 迁移失败：{ex.Message}");
            }
        }

        // 2. 迁移签发页历史孤立 PEM 文件（private_key_pkcs8.pem / public_key.pem）
        var hasLegacyPriv = File.Exists(privPath);
        var hasLegacyPub = File.Exists(pubPath);
        if (hasLegacyPriv || hasLegacyPub)
        {
            try
            {
                var priv = hasLegacyPriv
                    ? NormalizePem(await File.ReadAllTextAsync(privPath, cancellationToken).ConfigureAwait(false))
                    : string.Empty;
                var pub = hasLegacyPub
                    ? NormalizePem(await File.ReadAllTextAsync(pubPath, cancellationToken).ConfigureAwait(false))
                    : string.Empty;

                var privValid = !string.IsNullOrEmpty(priv) && RsaKeyValidator.ValidatePrivateKeyPem(priv).IsValid;
                var pubValid = !string.IsNullOrEmpty(pub) && RsaKeyValidator.ValidatePublicKeyPem(pub).IsValid;

                if (privValid && !pubValid)
                {
                    pub = RsaKeyValidator.DerivePublicKeyPem(priv);
                    pubValid = true;
                }

                // 若孤立的私钥与公钥不配对，保留私钥及其派生公钥，避免合并出损坏记录。
                if (privValid && pubValid && !RsaKeyValidator.AreKeysPaired(priv, pub))
                {
                    pub = RsaKeyValidator.DerivePublicKeyPem(priv);
                    warnings.Add("检测到历史孤立私钥与公钥不配对，已按私钥重新派生公钥迁移。");
                }

                if ((privValid || pubValid) && !existing.Any(e => IsSameKeyContent(e, privValid ? priv : string.Empty, pubValid ? pub : string.Empty)))
                {
                    var now = DateTimeOffset.UtcNow;
                    var migrated = new KeyRecord
                    {
                        Id = Guid.NewGuid(),
                        Name = EnsureUniqueName("历史导入密钥（自动迁移）", existing),
                        PrivateKey = privValid ? priv : string.Empty,
                        PublicKey = pubValid ? pub : string.Empty,
                        PublicKeyFingerprint = RsaKeyValidator.ComputePublicKeyFingerprint(pubValid ? pub : priv),
                        Notes = "从旧版独立 PEM 文件自动合并入库",
                        CreatedAtUtc = now,
                        UpdatedAtUtc = now,
                        IsDeleted = false
                    };

                    await _keyRepository.UpsertAsync(migrated, cancellationToken).ConfigureAwait(false);
                    existing.Add(migrated);
                    migratedStandalone = true;
                }

                if (hasLegacyPriv)
                {
                    BackupLegacyFile(privPath);
                }

                if (hasLegacyPub)
                {
                    BackupLegacyFile(pubPath);
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"历史独立 PEM 文件迁移失败：{ex.Message}");
            }
        }

        if (warnings.Count == 0)
        {
            await _preferences.SetAsync(PreferenceKeys.LegacyV31Migrated, "1", cancellationToken).ConfigureAwait(false);
        }

        return new LegacyMigrationSummary(
            migratedKeys > 0 || migratedStandalone || !alreadyDone,
            migratedKeys,
            migratedStandalone,
            warnings);
    }

    private static string NormalizePem(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal).Trim();

    private static bool IsSameKeyContent(KeyRecord existing, string priv, string pub)
    {
        var exPriv = NormalizePem(existing.PrivateKey);
        var exPub = NormalizePem(existing.PublicKey);

        if (!string.IsNullOrEmpty(priv) && !string.IsNullOrEmpty(exPriv))
        {
            return string.Equals(exPriv, priv, StringComparison.Ordinal);
        }

        if (!string.IsNullOrEmpty(pub) && !string.IsNullOrEmpty(exPub))
        {
            return string.Equals(exPub, pub, StringComparison.Ordinal);
        }

        return false;
    }

    private static string EnsureUniqueName(string baseName, IReadOnlyList<KeyRecord> existing)
    {
        var candidate = baseName;
        var index = 2;
        while (existing.Any(r => string.Equals(r.Name.Trim(), candidate, StringComparison.OrdinalIgnoreCase)))
        {
            candidate = $"{baseName} ({index})";
            index++;
        }

        return candidate;
    }

    private static void BackupLegacyFile(string sourcePath)
    {
        var backupPath = sourcePath + ".migrated.bak";
        if (File.Exists(backupPath))
        {
            backupPath = $"{sourcePath}.{DateTime.UtcNow:yyyyMMddHHmmss}.migrated.bak";
        }

        File.Move(sourcePath, backupPath);
    }
}
