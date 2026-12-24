using Microsoft.Data.Sqlite;

namespace Underdog.LicenseGenerator.Core.Storage;

/// <summary>
/// 统一工作区 SQLite 数据库基座（WAL 模式 + PRAGMA user_version 版本化迁移）。
/// </summary>
public sealed class WorkspaceDatabase : IDisposable
{
    public const int CurrentSchemaVersion = 1;
    private static int _sqliteInitialized;

    private readonly SemaphoreSlim _initGate = new(1, 1);
    private volatile bool _initialized;

    public WorkspaceDatabase(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("数据库路径不能为空。", nameof(databasePath));
        }

        DatabasePath = databasePath;
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        }.ToString();
    }

    public string DatabasePath { get; }

    public string ConnectionString { get; }

    public static void EnsureSqliteProviderInitialized()
    {
        if (Interlocked.Exchange(ref _sqliteInitialized, 1) == 0)
        {
            SQLitePCL.Batteries_V2.Init();
        }
    }

    public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        await _initGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            EnsureSqliteProviderInitialized();

            var dir = Path.GetDirectoryName(DatabasePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await using var conn = new SqliteConnection(ConnectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

            await ExecuteNonQueryAsync(conn, "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;", cancellationToken)
                .ConfigureAwait(false);

            var version = await GetUserVersionAsync(conn, cancellationToken).ConfigureAwait(false);
            if (version < 1)
            {
                await ApplySchemaV1Async(conn, cancellationToken).ConfigureAwait(false);
            }

            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryAsync(conn, "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;", cancellationToken)
            .ConfigureAwait(false);
        return conn;
    }

    public void ClearPool()
    {
        using var conn = new SqliteConnection(ConnectionString);
        SqliteConnection.ClearPool(conn);
    }

    public void Dispose()
    {
        ClearPool();
        _initGate.Dispose();
    }

    private static async Task<int> GetUserVersionAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        var value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(value ?? 0);
    }

    private static async Task ApplySchemaV1Async(SqliteConnection conn, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        try
        {
            const string ddl = """
                CREATE TABLE IF NOT EXISTS key_records (
                    id TEXT PRIMARY KEY NOT NULL,
                    name TEXT NOT NULL,
                    public_key_pem TEXT NOT NULL DEFAULT '',
                    protected_private_key TEXT NOT NULL DEFAULT '',
                    public_key_fingerprint TEXT NOT NULL DEFAULT '',
                    notes TEXT NOT NULL DEFAULT '',
                    created_at_utc TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL,
                    is_deleted INTEGER NOT NULL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS product_profiles (
                    id TEXT PRIMARY KEY NOT NULL,
                    name TEXT NOT NULL,
                    product_code TEXT NOT NULL,
                    default_key_id TEXT NULL,
                    scope_presets_json TEXT NOT NULL DEFAULT '{}',
                    import_mappings_json TEXT NOT NULL DEFAULT '[]',
                    notes TEXT NOT NULL DEFAULT '',
                    created_at_utc TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL,
                    is_deleted INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY (default_key_id) REFERENCES key_records(id) ON DELETE SET NULL
                );

                CREATE TABLE IF NOT EXISTS customers (
                    id TEXT PRIMARY KEY NOT NULL,
                    name TEXT NOT NULL,
                    contact TEXT NOT NULL DEFAULT '',
                    notes TEXT NOT NULL DEFAULT '',
                    default_claims_json TEXT NOT NULL DEFAULT '{}',
                    created_at_utc TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL,
                    is_deleted INTEGER NOT NULL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS issuance_batches (
                    id TEXT PRIMARY KEY NOT NULL,
                    product_profile_id TEXT NULL,
                    product_code TEXT NOT NULL DEFAULT '',
                    customer_id TEXT NULL,
                    customer_name TEXT NOT NULL DEFAULT '',
                    scope TEXT NOT NULL DEFAULT '',
                    license_type TEXT NOT NULL DEFAULT '',
                    item_count INTEGER NOT NULL DEFAULT 0,
                    note TEXT NOT NULL DEFAULT '',
                    issued_at_utc TEXT NOT NULL,
                    created_at_utc TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL,
                    is_deleted INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY (product_profile_id) REFERENCES product_profiles(id) ON DELETE SET NULL,
                    FOREIGN KEY (customer_id) REFERENCES customers(id) ON DELETE SET NULL
                );

                CREATE TABLE IF NOT EXISTS issuance_records (
                    id TEXT PRIMARY KEY NOT NULL,
                    batch_id TEXT NULL,
                    license_id TEXT NOT NULL,
                    product_profile_id TEXT NULL,
                    product_code TEXT NOT NULL DEFAULT '',
                    customer_id TEXT NULL,
                    customer_name TEXT NOT NULL DEFAULT '',
                    key_id TEXT NULL,
                    key_name TEXT NOT NULL DEFAULT '',
                    key_fingerprint TEXT NOT NULL DEFAULT '',
                    scope TEXT NOT NULL DEFAULT '',
                    license_type TEXT NOT NULL DEFAULT '',
                    is_permanent INTEGER NOT NULL DEFAULT 0,
                    issued_at_utc TEXT NOT NULL,
                    start_time_utc TEXT NOT NULL,
                    end_time_utc TEXT NULL,
                    warn_days INTEGER NOT NULL DEFAULT 15,
                    target_label TEXT NOT NULL DEFAULT '',
                    machine_code TEXT NOT NULL DEFAULT '',
                    machine_hash TEXT NOT NULL DEFAULT '',
                    claims_json TEXT NOT NULL DEFAULT '{}',
                    license_token TEXT NOT NULL DEFAULT '',
                    renewed_from_record_id TEXT NULL,
                    notes TEXT NOT NULL DEFAULT '',
                    created_at_utc TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL,
                    is_deleted INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY (batch_id) REFERENCES issuance_batches(id) ON DELETE SET NULL,
                    FOREIGN KEY (product_profile_id) REFERENCES product_profiles(id) ON DELETE SET NULL,
                    FOREIGN KEY (customer_id) REFERENCES customers(id) ON DELETE SET NULL,
                    FOREIGN KEY (key_id) REFERENCES key_records(id) ON DELETE SET NULL,
                    FOREIGN KEY (renewed_from_record_id) REFERENCES issuance_records(id) ON DELETE SET NULL
                );

                CREATE TABLE IF NOT EXISTS app_preferences (
                    pref_key TEXT PRIMARY KEY NOT NULL,
                    pref_value TEXT NOT NULL DEFAULT '',
                    updated_at_utc TEXT NOT NULL
                );

                CREATE UNIQUE INDEX IF NOT EXISTS idx_records_license_id
                    ON issuance_records(license_id);
                CREATE INDEX IF NOT EXISTS idx_records_customer_issued
                    ON issuance_records(customer_id, issued_at_utc DESC);
                CREATE INDEX IF NOT EXISTS idx_records_product_end
                    ON issuance_records(product_code, is_permanent, end_time_utc);
                CREATE INDEX IF NOT EXISTS idx_records_machine_hash
                    ON issuance_records(machine_hash, issued_at_utc DESC);
                CREATE INDEX IF NOT EXISTS idx_records_batch
                    ON issuance_records(batch_id);
                CREATE INDEX IF NOT EXISTS idx_keys_active_name
                    ON key_records(is_deleted, name COLLATE NOCASE);
                """;

            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = ddl;
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using (var verCmd = conn.CreateCommand())
            {
                verCmd.Transaction = tx;
                verCmd.CommandText = $"PRAGMA user_version = {CurrentSchemaVersion};";
                await verCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task ExecuteNonQueryAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
