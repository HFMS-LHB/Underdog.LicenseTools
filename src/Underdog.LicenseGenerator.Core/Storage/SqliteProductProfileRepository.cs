using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Storage;

/// <summary>
/// 产品方案 SQLite 仓储。
/// </summary>
public sealed class SqliteProductProfileRepository : IProductProfileRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly WorkspaceDatabase _db;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public SqliteProductProfileRepository(WorkspaceDatabase db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public async Task<IReadOnlyList<ProductProfile>> LoadAllAsync(
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = includeDeleted
            ? """
              SELECT id, name, product_code, default_key_id, scope_presets_json, import_mappings_json, notes, created_at_utc, updated_at_utc, is_deleted
              FROM product_profiles
              ORDER BY created_at_utc ASC, name COLLATE NOCASE ASC;
              """
            : """
              SELECT id, name, product_code, default_key_id, scope_presets_json, import_mappings_json, notes, created_at_utc, updated_at_utc, is_deleted
              FROM product_profiles
              WHERE is_deleted = 0
              ORDER BY created_at_utc ASC, name COLLATE NOCASE ASC;
              """;

        var list = new List<ProductProfile>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadRecord(reader));
        }

        return list;
    }

    public async Task<ProductProfile?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, product_code, default_key_id, scope_presets_json, import_mappings_json, notes, created_at_utc, updated_at_utc, is_deleted
            FROM product_profiles
            WHERE id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString("D"));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadRecord(reader)
            : null;
    }

    public async Task UpsertAsync(ProductProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await UpsertCoreAsync(conn, tx, profile, cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task SaveAllAsync(IReadOnlyList<ProductProfile> profiles, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profiles);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var profile in profiles)
                {
                    if (profile.Id == Guid.Empty)
                    {
                        profile.Id = Guid.NewGuid();
                    }

                    activeIds.Add(profile.Id.ToString("D"));
                    await UpsertCoreAsync(conn, tx, profile, cancellationToken).ConfigureAwait(false);
                }

                var existingIds = new List<string>();
                await using (var selectCmd = conn.CreateCommand())
                {
                    selectCmd.Transaction = tx;
                    selectCmd.CommandText = "SELECT id FROM product_profiles WHERE is_deleted = 0;";
                    await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        existingIds.Add(reader.GetString(0));
                    }
                }

                var nowText = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                foreach (var oldId in existingIds)
                {
                    if (!activeIds.Contains(oldId))
                    {
                        await using var delCmd = conn.CreateCommand();
                        delCmd.Transaction = tx;
                        delCmd.CommandText = "UPDATE product_profiles SET is_deleted = 1, updated_at_utc = $now WHERE id = $id;";
                        delCmd.Parameters.AddWithValue("$now", nowText);
                        delCmd.Parameters.AddWithValue("$id", oldId);
                        await delCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                }

                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task SoftDeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE product_profiles SET is_deleted = 1, updated_at_utc = $now WHERE id = $id;";
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$id", id.ToString("D"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private static async Task UpsertCoreAsync(SqliteConnection conn, SqliteTransaction tx, ProductProfile profile, CancellationToken ct)
    {
        if (profile.Id == Guid.Empty)
        {
            profile.Id = Guid.NewGuid();
        }

        var now = DateTimeOffset.UtcNow;
        if (profile.CreatedAtUtc == default)
        {
            profile.CreatedAtUtc = now;
        }

        if (profile.UpdatedAtUtc == default)
        {
            profile.UpdatedAtUtc = now;
        }

        var scopeJson = JsonSerializer.Serialize(profile.ScopePresets ?? new Dictionary<string, ScopePreset>(), JsonOptions);
        var mappingsJson = JsonSerializer.Serialize(profile.ImportMappings ?? new List<ImportMappingPreset>(), JsonOptions);

        // 若 default_key_id 指向的密钥行已不存在（如外键保护），退回 NULL 避免外键异常
        Guid? safeDefaultKeyId = profile.DefaultKeyId;
        if (safeDefaultKeyId.HasValue)
        {
            await using var checkCmd = conn.CreateCommand();
            checkCmd.Transaction = tx;
            checkCmd.CommandText = "SELECT 1 FROM key_records WHERE id = $kid LIMIT 1;";
            checkCmd.Parameters.AddWithValue("$kid", safeDefaultKeyId.Value.ToString("D"));
            if (await checkCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) == null)
            {
                safeDefaultKeyId = null;
            }
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO product_profiles (
                id, name, product_code, default_key_id, scope_presets_json, import_mappings_json,
                notes, created_at_utc, updated_at_utc, is_deleted
            ) VALUES (
                $id, $name, $code, $keyId, $scopes, $mappings,
                $notes, $created, $updated, $deleted
            )
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                product_code = excluded.product_code,
                default_key_id = excluded.default_key_id,
                scope_presets_json = excluded.scope_presets_json,
                import_mappings_json = excluded.import_mappings_json,
                notes = excluded.notes,
                updated_at_utc = excluded.updated_at_utc,
                is_deleted = excluded.is_deleted;
            """;

        cmd.Parameters.AddWithValue("$id", profile.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$name", profile.Name.Trim());
        cmd.Parameters.AddWithValue("$code", profile.ProductCode.Trim());
        cmd.Parameters.AddWithValue("$keyId", safeDefaultKeyId.HasValue ? safeDefaultKeyId.Value.ToString("D") : DBNull.Value);
        cmd.Parameters.AddWithValue("$scopes", scopeJson);
        cmd.Parameters.AddWithValue("$mappings", mappingsJson);
        cmd.Parameters.AddWithValue("$notes", profile.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$created", profile.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$updated", profile.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$deleted", profile.IsDeleted ? 1 : 0);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static ProductProfile ReadRecord(SqliteDataReader reader)
    {
        var rawPresets = JsonSerializer.Deserialize<Dictionary<string, ScopePreset>>(reader.GetString(4), JsonOptions)
            ?? new Dictionary<string, ScopePreset>();
        var caseInsensitivePresets = new Dictionary<string, ScopePreset>(rawPresets, StringComparer.OrdinalIgnoreCase);

        var mappings = JsonSerializer.Deserialize<List<ImportMappingPreset>>(reader.GetString(5), JsonOptions)
            ?? new List<ImportMappingPreset>();

        return new ProductProfile
        {
            Id = Guid.Parse(reader.GetString(0)),
            Name = reader.GetString(1),
            ProductCode = reader.GetString(2),
            DefaultKeyId = reader.IsDBNull(3) ? null : Guid.Parse(reader.GetString(3)),
            ScopePresets = caseInsensitivePresets,
            ImportMappings = mappings,
            Notes = reader.GetString(6),
            CreatedAtUtc = ParseTimestamp(reader.GetString(7)),
            UpdatedAtUtc = ParseTimestamp(reader.GetString(8)),
            IsDeleted = reader.GetInt32(9) != 0
        };
    }

    private static DateTimeOffset ParseTimestamp(string value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : DateTimeOffset.UtcNow;
}
