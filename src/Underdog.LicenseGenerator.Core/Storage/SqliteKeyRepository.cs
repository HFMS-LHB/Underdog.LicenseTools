using System.Globalization;
using Microsoft.Data.Sqlite;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Security;
using Underdog.LicenseGenerator.Core.Services;

namespace Underdog.LicenseGenerator.Core.Storage;

/// <summary>
/// 基于 SQLite 的密钥仓储：写入时透明加密私钥并补全公钥指纹，读取时自动解密。
/// </summary>
public sealed class SqliteKeyRepository : IKeyRepository
{
    private readonly WorkspaceDatabase _db;
    private readonly ISecretProtector _protector;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public SqliteKeyRepository(WorkspaceDatabase db, ISecretProtector protector)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
    }

    public async Task<IReadOnlyList<KeyRecord>> LoadAllAsync(
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = includeDeleted
            ? """
              SELECT id, name, public_key_pem, protected_private_key, public_key_fingerprint, notes, created_at_utc, updated_at_utc, is_deleted
              FROM key_records
              ORDER BY created_at_utc ASC, name COLLATE NOCASE ASC;
              """
            : """
              SELECT id, name, public_key_pem, protected_private_key, public_key_fingerprint, notes, created_at_utc, updated_at_utc, is_deleted
              FROM key_records
              WHERE is_deleted = 0
              ORDER BY created_at_utc ASC, name COLLATE NOCASE ASC;
              """;

        var list = new List<KeyRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadRecord(reader));
        }

        return list;
    }

    public async Task<KeyRecord?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, public_key_pem, protected_private_key, public_key_fingerprint, notes, created_at_utc, updated_at_utc, is_deleted
            FROM key_records
            WHERE id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString("D"));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadRecord(reader)
            : null;
    }

    public async Task UpsertAsync(KeyRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await UpsertCoreAsync(conn, tx, record, cancellationToken).ConfigureAwait(false);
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

    public async Task SaveAllAsync(IReadOnlyList<KeyRecord> records, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var record in records)
                {
                    if (record.Id == Guid.Empty)
                    {
                        record.Id = Guid.NewGuid();
                    }

                    activeIds.Add(record.Id.ToString("D"));
                    await UpsertCoreAsync(conn, tx, record, cancellationToken).ConfigureAwait(false);
                }

                // 将数据库中原有但不在新列表中的记录软删除（保留墓碑以备 WebDAV v2 同步）。
                var existingIds = new List<string>();
                await using (var selectCmd = conn.CreateCommand())
                {
                    selectCmd.Transaction = tx;
                    selectCmd.CommandText = "SELECT id FROM key_records WHERE is_deleted = 0;";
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
                        delCmd.CommandText = "UPDATE key_records SET is_deleted = 1, updated_at_utc = $now WHERE id = $id;";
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
            cmd.CommandText = "UPDATE key_records SET is_deleted = 1, updated_at_utc = $now WHERE id = $id;";
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$id", id.ToString("D"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task UpsertCoreAsync(SqliteConnection conn, SqliteTransaction tx, KeyRecord record, CancellationToken ct)
    {
        if (record.Id == Guid.Empty)
        {
            record.Id = Guid.NewGuid();
        }

        var now = DateTimeOffset.UtcNow;
        if (record.CreatedAtUtc == default)
        {
            record.CreatedAtUtc = now;
        }

        if (record.UpdatedAtUtc == default)
        {
            record.UpdatedAtUtc = now;
        }

        var fingerprint = !string.IsNullOrWhiteSpace(record.PublicKeyFingerprint)
            ? record.PublicKeyFingerprint.Trim()
            : RsaKeyValidator.ComputePublicKeyFingerprint(
                !string.IsNullOrWhiteSpace(record.PublicKey) ? record.PublicKey : record.PrivateKey);

        record.PublicKeyFingerprint = fingerprint;

        var protectedPrivate = string.IsNullOrWhiteSpace(record.PrivateKey)
            ? string.Empty
            : _protector.Protect(record.PrivateKey);

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO key_records (
                id, name, public_key_pem, protected_private_key, public_key_fingerprint,
                notes, created_at_utc, updated_at_utc, is_deleted
            ) VALUES (
                $id, $name, $pub, $priv, $fp,
                $notes, $created, $updated, $deleted
            )
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                public_key_pem = excluded.public_key_pem,
                protected_private_key = excluded.protected_private_key,
                public_key_fingerprint = excluded.public_key_fingerprint,
                notes = excluded.notes,
                updated_at_utc = excluded.updated_at_utc,
                is_deleted = excluded.is_deleted;
            """;

        cmd.Parameters.AddWithValue("$id", record.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$name", record.Name.Trim());
        cmd.Parameters.AddWithValue("$pub", record.PublicKey ?? string.Empty);
        cmd.Parameters.AddWithValue("$priv", protectedPrivate);
        cmd.Parameters.AddWithValue("$fp", fingerprint);
        cmd.Parameters.AddWithValue("$notes", record.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$created", record.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$updated", record.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$deleted", record.IsDeleted ? 1 : 0);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private KeyRecord ReadRecord(SqliteDataReader reader)
    {
        var protectedPrivate = reader.GetString(3);
        var publicKey = reader.GetString(2);
        var privateKey = string.IsNullOrEmpty(protectedPrivate)
            ? string.Empty
            : _protector.Unprotect(protectedPrivate);

        var fingerprint = reader.GetString(4);
        if (string.IsNullOrEmpty(fingerprint))
        {
            fingerprint = RsaKeyValidator.ComputePublicKeyFingerprint(
                !string.IsNullOrWhiteSpace(publicKey) ? publicKey : privateKey);
        }

        return new KeyRecord
        {
            Id = Guid.Parse(reader.GetString(0)),
            Name = reader.GetString(1),
            PublicKey = publicKey,
            PrivateKey = privateKey,
            PublicKeyFingerprint = fingerprint,
            Notes = reader.GetString(5),
            CreatedAtUtc = ParseTimestamp(reader.GetString(6)),
            UpdatedAtUtc = ParseTimestamp(reader.GetString(7)),
            IsDeleted = reader.GetInt32(8) != 0
        };
    }

    private static DateTimeOffset ParseTimestamp(string value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : DateTimeOffset.UtcNow;
}
