using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Storage;

/// <summary>
/// 客户/经销商档案 SQLite 仓储。
/// </summary>
public sealed class SqliteCustomerRepository : ICustomerRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly WorkspaceDatabase _db;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public SqliteCustomerRepository(WorkspaceDatabase db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public async Task<IReadOnlyList<CustomerRecord>> LoadAllAsync(
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = includeDeleted
            ? """
              SELECT id, name, contact, notes, default_claims_json, created_at_utc, updated_at_utc, is_deleted
              FROM customers
              ORDER BY name COLLATE NOCASE ASC, created_at_utc ASC;
              """
            : """
              SELECT id, name, contact, notes, default_claims_json, created_at_utc, updated_at_utc, is_deleted
              FROM customers
              WHERE is_deleted = 0
              ORDER BY name COLLATE NOCASE ASC, created_at_utc ASC;
              """;

        var list = new List<CustomerRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadRecord(reader));
        }

        return list;
    }

    public async Task<CustomerRecord?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, contact, notes, default_claims_json, created_at_utc, updated_at_utc, is_deleted
            FROM customers
            WHERE id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString("D"));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadRecord(reader)
            : null;
    }

    public async Task UpsertAsync(CustomerRecord customer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customer);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await UpsertCoreAsync(conn, tx, customer, cancellationToken).ConfigureAwait(false);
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

    public async Task SaveAllAsync(IReadOnlyList<CustomerRecord> customers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customers);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await _db.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var customer in customers)
                {
                    if (customer.Id == Guid.Empty)
                    {
                        customer.Id = Guid.NewGuid();
                    }

                    activeIds.Add(customer.Id.ToString("D"));
                    await UpsertCoreAsync(conn, tx, customer, cancellationToken).ConfigureAwait(false);
                }

                var existingIds = new List<string>();
                await using (var selectCmd = conn.CreateCommand())
                {
                    selectCmd.Transaction = tx;
                    selectCmd.CommandText = "SELECT id FROM customers WHERE is_deleted = 0;";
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
                        delCmd.CommandText = "UPDATE customers SET is_deleted = 1, updated_at_utc = $now WHERE id = $id;";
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
            cmd.CommandText = "UPDATE customers SET is_deleted = 1, updated_at_utc = $now WHERE id = $id;";
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$id", id.ToString("D"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private static async Task UpsertCoreAsync(SqliteConnection conn, SqliteTransaction tx, CustomerRecord customer, CancellationToken ct)
    {
        if (customer.Id == Guid.Empty)
        {
            customer.Id = Guid.NewGuid();
        }

        var now = DateTimeOffset.UtcNow;
        if (customer.CreatedAtUtc == default)
        {
            customer.CreatedAtUtc = now;
        }

        if (customer.UpdatedAtUtc == default)
        {
            customer.UpdatedAtUtc = now;
        }

        var claimsJson = JsonSerializer.Serialize(customer.DefaultClaims ?? new Dictionary<string, string>(), JsonOptions);

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO customers (
                id, name, contact, notes, default_claims_json, created_at_utc, updated_at_utc, is_deleted
            ) VALUES (
                $id, $name, $contact, $notes, $claims, $created, $updated, $deleted
            )
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                contact = excluded.contact,
                notes = excluded.notes,
                default_claims_json = excluded.default_claims_json,
                updated_at_utc = excluded.updated_at_utc,
                is_deleted = excluded.is_deleted;
            """;

        cmd.Parameters.AddWithValue("$id", customer.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$name", customer.Name.Trim());
        cmd.Parameters.AddWithValue("$contact", customer.Contact ?? string.Empty);
        cmd.Parameters.AddWithValue("$notes", customer.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$claims", claimsJson);
        cmd.Parameters.AddWithValue("$created", customer.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$updated", customer.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$deleted", customer.IsDeleted ? 1 : 0);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static CustomerRecord ReadRecord(SqliteDataReader reader)
    {
        var rawClaims = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(4), JsonOptions)
            ?? new Dictionary<string, string>();
        return new CustomerRecord
        {
            Id = Guid.Parse(reader.GetString(0)),
            Name = reader.GetString(1),
            Contact = reader.GetString(2),
            Notes = reader.GetString(3),
            DefaultClaims = new Dictionary<string, string>(rawClaims, StringComparer.OrdinalIgnoreCase),
            CreatedAtUtc = ParseTimestamp(reader.GetString(5)),
            UpdatedAtUtc = ParseTimestamp(reader.GetString(6)),
            IsDeleted = reader.GetInt32(7) != 0
        };
    }

    private static DateTimeOffset ParseTimestamp(string value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : DateTimeOffset.UtcNow;
}
