using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Security;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Core.Storage;
using Underdog.LicenseSigning;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class SqliteStorageAndMigrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly WorkspaceDatabase _db;
    private readonly AesGcmSecretProtector _protector;

    public SqliteStorageAndMigrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "underdog-lic-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new WorkspaceDatabase(Path.Combine(_tempDir, "workspace.db"));
        _protector = new AesGcmSecretProtector(RandomNumberGenerator.GetBytes(32));
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task KeyRepository_EncryptsPrivateKeyAtRest_AndSoftDeletes()
    {
        var (pub, priv) = LicenseSigner.GenerateKeyPair();
        var repo = new SqliteKeyRepository(_db, _protector);

        var record = new KeyRecord
        {
            Name = "生产主密钥",
            PrivateKey = priv,
            PublicKey = pub,
            Notes = "用于测试加密落盘"
        };

        await repo.UpsertAsync(record);

        // 直接查底层 SQLite 字段，确认私钥已密文落盘而非明文
        await using (var conn = await _db.OpenConnectionAsync())
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT protected_private_key, public_key_fingerprint FROM key_records WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", record.Id.ToString("D"));
            await using var reader = await cmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            var storedPriv = reader.GetString(0);
            var storedFp = reader.GetString(1);
            Assert.StartsWith(_protector.SchemePrefix, storedPriv);
            Assert.DoesNotContain("BEGIN PRIVATE KEY", storedPriv);
            Assert.Equal(RsaKeyValidator.ComputePublicKeyFingerprint(pub), storedFp);
        }

        var loaded = await repo.LoadAllAsync();
        Assert.Single(loaded);
        Assert.Equal(priv, loaded[0].PrivateKey);
        Assert.Equal(pub, loaded[0].PublicKey);
        Assert.Equal(RsaKeyValidator.ComputePublicKeyFingerprint(pub), loaded[0].PublicKeyFingerprint);

        await repo.SoftDeleteAsync(record.Id);
        Assert.Empty(await repo.LoadAllAsync(includeDeleted: false));
        var withDeleted = await repo.LoadAllAsync(includeDeleted: true);
        Assert.Single(withDeleted);
        Assert.True(withDeleted[0].IsDeleted);
    }

    [Fact]
    public async Task PreferenceStore_GetSetOverwriteDelete()
    {
        var store = new SqlitePreferenceStore(_db);
        Assert.Null(await store.GetAsync(PreferenceKeys.LastActiveKeyId));

        var id = Guid.NewGuid().ToString("D");
        await store.SetAsync(PreferenceKeys.LastActiveKeyId, id);
        Assert.Equal(id, await store.GetAsync(PreferenceKeys.LastActiveKeyId));

        await store.SetAsync(PreferenceKeys.LastActiveKeyId, null);
        Assert.Null(await store.GetAsync(PreferenceKeys.LastActiveKeyId));
    }

    [Fact]
    public async Task LegacyDataMigrator_MigratesKeysJsonAndStandalonePem_Idempotently()
    {
        var (pub1, priv1) = LicenseSigner.GenerateKeyPair();
        var (pub2, priv2) = LicenseSigner.GenerateKeyPair();
        var legacyId = Guid.NewGuid();

        // 模拟旧版明文 keys.json（故意不带公钥，测试自动派生）与独立 private_key_pkcs8.pem
        var legacyKeysJson = JsonSerializer.Serialize(new[]
        {
            new { id = legacyId, name = "旧版主密钥", privateKey = priv1, publicKey = "" }
        });
        await File.WriteAllTextAsync(Path.Combine(_tempDir, LegacyDataMigrator.LegacyKeysFileName), legacyKeysJson);
        await File.WriteAllTextAsync(Path.Combine(_tempDir, LegacyDataMigrator.LegacyPrivatePemFileName), priv2);

        var repo = new SqliteKeyRepository(_db, _protector);
        var prefs = new SqlitePreferenceStore(_db);
        var migrator = new LegacyDataMigrator(_tempDir, repo, prefs);

        var first = await migrator.MigrateIfNeededAsync();
        Assert.True(first.Performed);
        Assert.Equal(1, first.MigratedKeyRecords);
        Assert.True(first.MigratedStandalonePem);
        Assert.Empty(first.Warnings);

        Assert.False(File.Exists(Path.Combine(_tempDir, LegacyDataMigrator.LegacyKeysFileName)));
        Assert.True(File.Exists(Path.Combine(_tempDir, LegacyDataMigrator.LegacyKeysFileName + ".migrated.bak")));
        Assert.False(File.Exists(Path.Combine(_tempDir, LegacyDataMigrator.LegacyPrivatePemFileName)));
        Assert.True(File.Exists(Path.Combine(_tempDir, LegacyDataMigrator.LegacyPrivatePemFileName + ".migrated.bak")));

        var all = await repo.LoadAllAsync();
        Assert.Equal(2, all.Count);
        var migrated1 = Assert.Single(all, k => k.Id == legacyId);
        Assert.True(RsaKeyValidator.AreKeysPaired(migrated1.PrivateKey, migrated1.PublicKey));
        Assert.Equal(RsaKeyValidator.ComputePublicKeyFingerprint(pub1), migrated1.PublicKeyFingerprint);

        var migrated2 = Assert.Single(all, k => k.Id != legacyId);
        Assert.True(RsaKeyValidator.AreKeysPaired(migrated2.PrivateKey, migrated2.PublicKey));
        Assert.Equal(RsaKeyValidator.ComputePublicKeyFingerprint(pub2), migrated2.PublicKeyFingerprint);

        // 二次运行严格幂等
        var second = await migrator.MigrateIfNeededAsync();
        Assert.False(second.Performed);
        Assert.Equal(0, second.MigratedKeyRecords);
        Assert.False(second.MigratedStandalonePem);
    }
}
