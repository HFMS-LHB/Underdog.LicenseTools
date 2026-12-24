using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Storage;

/// <summary>
/// 签发台账（批次 + 明细）SQLite 仓储，支持快速检索与基于 LicenseId 的跨端幂等合并。
/// </summary>
public sealed class SqliteLedgerRepository : ILedgerRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly WorkspaceDatabase _db;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public SqliteLedgerRepository(WorkspaceDatabase db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public async Task RecordIssuanceAsync(
        IssuanceBatch? batch,
        IReadOnlyList<IssuanceRecord> records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);
        if (records.Count == 0 && batch == null)
        {
            return;
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (batch != null)
                {
                    await UpsertBatchCoreAsync(conn, tx, batch, cancellationToken).ConfigureAwait(false);
                }

                foreach (var record in records)
                {
                    await UpsertRecordCoreAsync(conn, tx, record, cancellationToken).ConfigureAwait(false);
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

    public async Task<IReadOnlyList<IssuanceRecord>> LoadRecordsAsync(
        LedgerQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        query ??= new LedgerQuery();

        await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();

        var sql = new StringBuilder("""
            SELECT
                id, batch_id, license_id, product_profile_id, product_code,
                customer_id, customer_name, key_id, key_name, key_fingerprint,
                scope, license_type, is_permanent, issued_at_utc, start_time_utc,
                end_time_utc, warn_days, target_label, machine_code, machine_hash,
                claims_json, license_token, renewed_from_record_id, notes,
                created_at_utc, updated_at_utc, is_deleted
            FROM issuance_records
            WHERE 1 = 1
            """);

        if (!query.IncludeDeleted)
        {
            sql.Append(" AND is_deleted = 0");
        }

        if (!string.IsNullOrWhiteSpace(query.ProductCode))
        {
            sql.Append(" AND LOWER(product_code) = LOWER($productCode)");
            cmd.Parameters.AddWithValue("$productCode", query.ProductCode.Trim());
        }

        if (query.CustomerId.HasValue)
        {
            sql.Append(" AND customer_id = $customerId");
            cmd.Parameters.AddWithValue("$customerId", query.CustomerId.Value.ToString("D"));
        }

        if (!string.IsNullOrWhiteSpace(query.Scope))
        {
            sql.Append(" AND LOWER(scope) = LOWER($scope)");
            cmd.Parameters.AddWithValue("$scope", query.Scope.Trim());
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            sql.Append("""
                 AND (
                    customer_name LIKE $q COLLATE NOCASE
                    OR product_code LIKE $q COLLATE NOCASE
                    OR target_label LIKE $q COLLATE NOCASE
                    OR license_id LIKE $q COLLATE NOCASE
                    OR claims_json LIKE $q COLLATE NOCASE
                    OR notes LIKE $q COLLATE NOCASE
                )
                """);
            cmd.Parameters.AddWithValue("$q", "%" + query.SearchText.Trim() + "%");
        }

        sql.Append(" ORDER BY issued_at_utc DESC, created_at_utc DESC;");
        cmd.CommandText = sql.ToString();

        var list = new List<IssuanceRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadRecord(reader));
        }

        return list;
    }

    public async Task<IReadOnlyList<IssuanceBatch>> LoadBatchesAsync(
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = includeDeleted
            ? """
              SELECT id, product_profile_id, product_code, customer_id, customer_name, scope, license_type, item_count, note, issued_at_utc, created_at_utc, updated_at_utc, is_deleted
              FROM issuance_batches
              ORDER BY issued_at_utc DESC, created_at_utc DESC;
              """
            : """
              SELECT id, product_profile_id, product_code, customer_id, customer_name, scope, license_type, item_count, note, issued_at_utc, created_at_utc, updated_at_utc, is_deleted
              FROM issuance_batches
              WHERE is_deleted = 0
              ORDER BY issued_at_utc DESC, created_at_utc DESC;
              """;

        var list = new List<IssuanceBatch>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadBatch(reader));
        }

        return list;
    }

    public async Task SoftDeleteRecordAsync(Guid recordId, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE issuance_records SET is_deleted = 1, updated_at_utc = $now WHERE id = $id;";
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$id", recordId.ToString("D"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task SoftDeleteBatchAsync(Guid batchId, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var nowText = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                var batchIdText = batchId.ToString("D");

                await using (var cmd1 = conn.CreateCommand())
                {
                    cmd1.Transaction = tx;
                    cmd1.CommandText = "UPDATE issuance_batches SET is_deleted = 1, updated_at_utc = $now WHERE id = $id;";
                    cmd1.Parameters.AddWithValue("$now", nowText);
                    cmd1.Parameters.AddWithValue("$id", batchIdText);
                    await cmd1.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await using (var cmd2 = conn.CreateCommand())
                {
                    cmd2.Transaction = tx;
                    cmd2.CommandText = "UPDATE issuance_records SET is_deleted = 1, updated_at_utc = $now WHERE batch_id = $id;";
                    cmd2.Parameters.AddWithValue("$now", nowText);
                    cmd2.Parameters.AddWithValue("$id", batchIdText);
                    await cmd2.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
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

    public async Task MergeAllAsync(
        IReadOnlyList<IssuanceBatch> batches,
        IReadOnlyList<IssuanceRecord> records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(records);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                foreach (var batch in batches)
                {
                    await UpsertBatchCoreAsync(conn, tx, batch, cancellationToken).ConfigureAwait(false);
                }

                // 先插入没有 renewed_from_record_id 的记录，避免外键顺序依赖
                foreach (var record in records.OrderBy(r => r.RenewedFromRecordId.HasValue ? 1 : 0))
                {
                    await UpsertRecordCoreAsync(conn, tx, record, cancellationToken).ConfigureAwait(false);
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

    private static async Task UpsertBatchCoreAsync(SqliteConnection conn, SqliteTransaction tx, IssuanceBatch batch, CancellationToken ct)
    {
        if (batch.Id == Guid.Empty)
        {
            batch.Id = Guid.NewGuid();
        }

        var now = DateTimeOffset.UtcNow;
        if (batch.IssuedAtUtc == default) batch.IssuedAtUtc = now;
        if (batch.CreatedAtUtc == default) batch.CreatedAtUtc = now;
        if (batch.UpdatedAtUtc == default) batch.UpdatedAtUtc = now;

        var safeProfileId = await ValidateForeignKeyAsync(conn, tx, "product_profiles", batch.ProductProfileId, ct).ConfigureAwait(false);
        var safeCustomerId = await ValidateForeignKeyAsync(conn, tx, "customers", batch.CustomerId, ct).ConfigureAwait(false);

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO issuance_batches (
                id, product_profile_id, product_code, customer_id, customer_name,
                scope, license_type, item_count, note, issued_at_utc,
                created_at_utc, updated_at_utc, is_deleted
            ) VALUES (
                $id, $pid, $pcode, $cid, $cname,
                $scope, $ltype, $count, $note, $issued,
                $created, $updated, $deleted
            )
            ON CONFLICT(id) DO UPDATE SET
                product_profile_id = excluded.product_profile_id,
                product_code = excluded.product_code,
                customer_id = excluded.customer_id,
                customer_name = excluded.customer_name,
                scope = excluded.scope,
                license_type = excluded.license_type,
                item_count = excluded.item_count,
                note = excluded.note,
                updated_at_utc = excluded.updated_at_utc,
                is_deleted = excluded.is_deleted;
            """;

        cmd.Parameters.AddWithValue("$id", batch.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$pid", DbGuid(safeProfileId));
        cmd.Parameters.AddWithValue("$pcode", batch.ProductCode ?? string.Empty);
        cmd.Parameters.AddWithValue("$cid", DbGuid(safeCustomerId));
        cmd.Parameters.AddWithValue("$cname", batch.CustomerName ?? string.Empty);
        cmd.Parameters.AddWithValue("$scope", batch.Scope ?? string.Empty);
        cmd.Parameters.AddWithValue("$ltype", batch.LicenseType ?? string.Empty);
        cmd.Parameters.AddWithValue("$count", batch.ItemCount);
        cmd.Parameters.AddWithValue("$note", batch.Note ?? string.Empty);
        cmd.Parameters.AddWithValue("$issued", batch.IssuedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$created", batch.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$updated", batch.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$deleted", batch.IsDeleted ? 1 : 0);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task UpsertRecordCoreAsync(SqliteConnection conn, SqliteTransaction tx, IssuanceRecord record, CancellationToken ct)
    {
        if (record.Id == Guid.Empty)
        {
            record.Id = Guid.NewGuid();
        }

        if (string.IsNullOrWhiteSpace(record.LicenseId))
        {
            record.LicenseId = Guid.NewGuid().ToString("N");
        }

        var now = DateTimeOffset.UtcNow;
        if (record.IssuedAtUtc == default) record.IssuedAtUtc = now;
        if (record.CreatedAtUtc == default) record.CreatedAtUtc = now;
        if (record.UpdatedAtUtc == default) record.UpdatedAtUtc = now;

        var safeBatchId = await ValidateForeignKeyAsync(conn, tx, "issuance_batches", record.BatchId, ct).ConfigureAwait(false);
        var safeProfileId = await ValidateForeignKeyAsync(conn, tx, "product_profiles", record.ProductProfileId, ct).ConfigureAwait(false);
        var safeCustomerId = await ValidateForeignKeyAsync(conn, tx, "customers", record.CustomerId, ct).ConfigureAwait(false);
        var safeKeyId = await ValidateForeignKeyAsync(conn, tx, "key_records", record.KeyId, ct).ConfigureAwait(false);
        var safeRenewedFromId = await ValidateForeignKeyAsync(conn, tx, "issuance_records", record.RenewedFromRecordId, ct).ConfigureAwait(false);

        var claimsJson = JsonSerializer.Serialize(record.Claims ?? new Dictionary<string, string>(), JsonOptions);

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO issuance_records (
                id, batch_id, license_id, product_profile_id, product_code,
                customer_id, customer_name, key_id, key_name, key_fingerprint,
                scope, license_type, is_permanent, issued_at_utc, start_time_utc,
                end_time_utc, warn_days, target_label, machine_code, machine_hash,
                claims_json, license_token, renewed_from_record_id, notes,
                created_at_utc, updated_at_utc, is_deleted
            ) VALUES (
                $id, $bid, $lid, $pid, $pcode,
                $cid, $cname, $kid, $kname, $kfp,
                $scope, $ltype, $perm, $issued, $start,
                $end, $warn, $label, $mcode, $mhash,
                $claims, $token, $renewed, $notes,
                $created, $updated, $deleted
            )
            ON CONFLICT(license_id) DO UPDATE SET
                batch_id = excluded.batch_id,
                product_profile_id = excluded.product_profile_id,
                product_code = excluded.product_code,
                customer_id = excluded.customer_id,
                customer_name = excluded.customer_name,
                key_id = excluded.key_id,
                key_name = excluded.key_name,
                key_fingerprint = excluded.key_fingerprint,
                target_label = excluded.target_label,
                notes = excluded.notes,
                updated_at_utc = excluded.updated_at_utc,
                is_deleted = excluded.is_deleted;
            """;

        cmd.Parameters.AddWithValue("$id", record.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$bid", DbGuid(safeBatchId));
        cmd.Parameters.AddWithValue("$lid", record.LicenseId.Trim());
        cmd.Parameters.AddWithValue("$pid", DbGuid(safeProfileId));
        cmd.Parameters.AddWithValue("$pcode", record.ProductCode ?? string.Empty);
        cmd.Parameters.AddWithValue("$cid", DbGuid(safeCustomerId));
        cmd.Parameters.AddWithValue("$cname", record.CustomerName ?? string.Empty);
        cmd.Parameters.AddWithValue("$kid", DbGuid(safeKeyId));
        cmd.Parameters.AddWithValue("$kname", record.KeyName ?? string.Empty);
        cmd.Parameters.AddWithValue("$kfp", record.KeyFingerprint ?? string.Empty);
        cmd.Parameters.AddWithValue("$scope", record.Scope ?? string.Empty);
        cmd.Parameters.AddWithValue("$ltype", record.LicenseType ?? string.Empty);
        cmd.Parameters.AddWithValue("$perm", record.IsPermanent ? 1 : 0);
        cmd.Parameters.AddWithValue("$issued", record.IssuedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$start", record.StartTimeUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$end", record.EndTimeUtc.HasValue
            ? record.EndTimeUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("$warn", record.WarnDays);
        cmd.Parameters.AddWithValue("$label", record.TargetLabel ?? string.Empty);
        cmd.Parameters.AddWithValue("$mcode", record.MachineCode ?? string.Empty);
        cmd.Parameters.AddWithValue("$mhash", record.MachineHash ?? string.Empty);
        cmd.Parameters.AddWithValue("$claims", claimsJson);
        cmd.Parameters.AddWithValue("$token", record.LicenseToken ?? string.Empty);
        cmd.Parameters.AddWithValue("$renewed", DbGuid(safeRenewedFromId));
        cmd.Parameters.AddWithValue("$notes", record.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$created", record.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$updated", record.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$deleted", record.IsDeleted ? 1 : 0);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<Guid?> ValidateForeignKeyAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string tableName,
        Guid? id,
        CancellationToken ct)
    {
        if (!id.HasValue)
        {
            return null;
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT 1 FROM {tableName} WHERE id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.Value.ToString("D"));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) != null ? id : null;
    }

    private static object DbGuid(Guid? id) => id.HasValue ? id.Value.ToString("D") : DBNull.Value;

    private static IssuanceBatch ReadBatch(SqliteDataReader r) => new()
    {
        Id = Guid.Parse(r.GetString(0)),
        ProductProfileId = r.IsDBNull(1) ? null : Guid.Parse(r.GetString(1)),
        ProductCode = r.GetString(2),
        CustomerId = r.IsDBNull(3) ? null : Guid.Parse(r.GetString(3)),
        CustomerName = r.GetString(4),
        Scope = r.GetString(5),
        LicenseType = r.GetString(6),
        ItemCount = r.GetInt32(7),
        Note = r.GetString(8),
        IssuedAtUtc = ParseTimestamp(r.GetString(9)),
        CreatedAtUtc = ParseTimestamp(r.GetString(10)),
        UpdatedAtUtc = ParseTimestamp(r.GetString(11)),
        IsDeleted = r.GetInt32(12) != 0
    };

    private static IssuanceRecord ReadRecord(SqliteDataReader r)
    {
        var rawClaims = JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(20), JsonOptions)
            ?? new Dictionary<string, string>();
        return new IssuanceRecord
        {
            Id = Guid.Parse(r.GetString(0)),
            BatchId = r.IsDBNull(1) ? null : Guid.Parse(r.GetString(1)),
            LicenseId = r.GetString(2),
            ProductProfileId = r.IsDBNull(3) ? null : Guid.Parse(r.GetString(3)),
            ProductCode = r.GetString(4),
            CustomerId = r.IsDBNull(5) ? null : Guid.Parse(r.GetString(5)),
            CustomerName = r.GetString(6),
            KeyId = r.IsDBNull(7) ? null : Guid.Parse(r.GetString(7)),
            KeyName = r.GetString(8),
            KeyFingerprint = r.GetString(9),
            Scope = r.GetString(10),
            LicenseType = r.GetString(11),
            IsPermanent = r.GetInt32(12) != 0,
            IssuedAtUtc = ParseTimestamp(r.GetString(13)),
            StartTimeUtc = ParseTimestamp(r.GetString(14)),
            EndTimeUtc = r.IsDBNull(15) ? null : ParseTimestamp(r.GetString(15)),
            WarnDays = r.GetInt32(16),
            TargetLabel = r.GetString(17),
            MachineCode = r.GetString(18),
            MachineHash = r.GetString(19),
            Claims = new Dictionary<string, string>(rawClaims, StringComparer.OrdinalIgnoreCase),
            LicenseToken = r.GetString(21),
            RenewedFromRecordId = r.IsDBNull(22) ? null : Guid.Parse(r.GetString(22)),
            Notes = r.GetString(23),
            CreatedAtUtc = ParseTimestamp(r.GetString(24)),
            UpdatedAtUtc = ParseTimestamp(r.GetString(25)),
            IsDeleted = r.GetInt32(26) != 0
        };
    }

    private static DateTimeOffset ParseTimestamp(string value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : DateTimeOffset.UtcNow;
}
