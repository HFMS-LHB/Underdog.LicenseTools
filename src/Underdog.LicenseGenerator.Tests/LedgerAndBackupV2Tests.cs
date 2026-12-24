using System.Security.Cryptography;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Core.Storage;
using Underdog.LicenseSigning;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class LedgerAndBackupV2Tests : IDisposable
{
    private readonly string _tempDir;
    private readonly WorkspaceDatabase _db;

    public LedgerAndBackupV2Tests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "underdog-m3-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new WorkspaceDatabase(Path.Combine(_tempDir, "workspace.db"));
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
    public async Task LedgerRepository_RecordSearchAggregateAndSoftDelete()
    {
        var repo = new SqliteLedgerRepository(_db);
        var now = new DateTimeOffset(2026, 12, 24, 2, 0, 0, TimeSpan.Zero);

        var batch = new IssuanceBatch
        {
            ProductCode = "SmartCab",
            CustomerName = "星辰科技",
            Scope = LicenseScopes.Device,
            LicenseType = LicenseTypes.Official,
            ItemCount = 2,
            IssuedAtUtc = now
        };

        var r1Old = new IssuanceRecord
        {
            BatchId = batch.Id,
            LicenseId = "lic-cab01-old",
            ProductCode = "SmartCab",
            CustomerName = "星辰科技",
            Scope = LicenseScopes.Device,
            LicenseType = LicenseTypes.Official,
            IssuedAtUtc = now.AddDays(-60),
            StartTimeUtc = now.AddDays(-60),
            EndTimeUtc = now.AddDays(5), // 即将到期
            WarnDays = 15,
            TargetLabel = "CAB-001",
            MachineCode = "UGM3.AAA",
            MachineHash = "HASH-01",
            Claims = new() { ["oemCode"] = "dealer-alpha", ["deviceModel"] = "S200" },
            LicenseToken = "UGL3.OLD.SIG"
        };

        var r1Renewed = new IssuanceRecord
        {
            LicenseId = "lic-cab01-new",
            ProductCode = "SmartCab",
            CustomerName = "星辰科技",
            Scope = LicenseScopes.Device,
            LicenseType = LicenseTypes.Official,
            IssuedAtUtc = now,
            StartTimeUtc = now.AddDays(-60),
            EndTimeUtc = now.AddDays(370), // 已续期有效
            WarnDays = 15,
            TargetLabel = "CAB-001",
            MachineCode = "UGM3.AAA",
            MachineHash = "HASH-01",
            Claims = new() { ["oemCode"] = "dealer-alpha" },
            LicenseToken = "UGL3.NEW.SIG",
            RenewedFromRecordId = r1Old.Id
        };

        var r2Expiring = new IssuanceRecord
        {
            BatchId = batch.Id,
            LicenseId = "lic-cab02",
            ProductCode = "SmartCab",
            CustomerName = "星辰科技",
            Scope = LicenseScopes.Device,
            LicenseType = LicenseTypes.Official,
            IssuedAtUtc = now.AddDays(-30),
            StartTimeUtc = now.AddDays(-30),
            EndTimeUtc = now.AddDays(10), // 即将到期
            WarnDays = 15,
            TargetLabel = "CAB-002",
            MachineCode = "UGM3.BBB",
            MachineHash = "HASH-02",
            Claims = new() { ["oemCode"] = "dealer-alpha" },
            LicenseToken = "UGL3.B2.SIG"
        };

        await repo.RecordIssuanceAsync(batch, [r1Old, r2Expiring]);
        await repo.RecordIssuanceAsync(null, [r1Renewed]);

        // 按 Claim 关键字检索
        var search = await repo.LoadRecordsAsync(new LedgerQuery(SearchText: "dealer-alpha"));
        Assert.Equal(3, search.Count);

        // 按设备聚合最新状态：CAB-001 合并 2 条历史取最新有效记录，CAB-002 排最前（即将到期）
        var snapshots = LedgerAnalyticsService.BuildLatestDeviceSnapshots(search, now, defaultExpiringDays: 30);
        Assert.Equal(2, snapshots.Count);
        Assert.Equal("CAB-002", snapshots[0].LatestRecord.TargetLabel);
        Assert.Equal(LedgerExpiryState.ExpiringSoon, snapshots[0].ExpiryState);
        Assert.Equal("CAB-001", snapshots[1].LatestRecord.TargetLabel);
        Assert.Equal(2, snapshots[1].HistoryCount);
        Assert.Equal(LedgerExpiryState.Valid, snapshots[1].ExpiryState);

        // 软删除单条
        await repo.SoftDeleteRecordAsync(r2Expiring.Id);
        Assert.Equal(2, (await repo.LoadRecordsAsync()).Count);
        Assert.Equal(3, (await repo.LoadRecordsAsync(new LedgerQuery(IncludeDeleted: true))).Count);
    }

    [Fact]
    public void WorkspaceBackupCodec_V2EncryptedRoundtrip_AndV1Detection()
    {
        var (pub, priv) = LicenseSigner.GenerateKeyPair();
        var doc = new WorkspaceBackupDocumentV2
        {
            Source = "windows",
            ExportedAtUtc = DateTimeOffset.UtcNow,
            IncludesLedger = true,
            Snapshot = new WorkspaceSnapshot
            {
                Keys = [new KeyRecord { Name = "MainKey", PrivateKey = priv, PublicKey = pub }],
                Customers = [new CustomerRecord { Name = "星辰科技", DefaultClaims = new() { ["oemCode"] = "dealer-a" } }],
                Records = [new IssuanceRecord { LicenseId = "lic-001", ProductCode = "Demo", LicenseToken = "UGL3.X.Y" }]
            }
        };

        var encryptedJson = WorkspaceBackupCodec.SerializeV2(doc, "MyBackupPass!2026");
        Assert.DoesNotContain("BEGIN PRIVATE KEY", encryptedJson);
        Assert.DoesNotContain("dealer-a", encryptedJson);

        var inspection = WorkspaceBackupCodec.Inspect(encryptedJson);
        Assert.Equal(BackupFormatKind.V2Encrypted, inspection.Kind);
        Assert.True(inspection.IncludesLedger);
        Assert.Equal("windows", inspection.Source);

        // 错误口令拦截
        Assert.ThrowsAny<CryptographicException>(() => WorkspaceBackupCodec.DeserializeV2(encryptedJson, "WrongPass"));

        // 正确口令无损还原
        var restored = WorkspaceBackupCodec.DeserializeV2(encryptedJson, "MyBackupPass!2026");
        Assert.Single(restored.Snapshot.Keys);
        Assert.Equal(priv, restored.Snapshot.Keys[0].PrivateKey);
        Assert.Single(restored.Snapshot.Customers);
        Assert.Single(restored.Snapshot.Records);

        // 兼容检测旧版 v1 密钥备份
        const string legacyV1 = """{"app":"码上授权","source":"android","records":[{"name":"OldKey"}]}""";
        var v1Inspect = WorkspaceBackupCodec.Inspect(legacyV1);
        Assert.Equal(BackupFormatKind.LegacyV1Keys, v1Inspect.Kind);
        Assert.Equal("android", v1Inspect.Source);
    }

    [Fact]
    public void WorkspaceBackupMerger_LosslessCrossDeviceMerge_PreservesBothLedgersAndRenamesCollisions()
    {
        var now = DateTimeOffset.UtcNow;
        var sharedCustomerId = Guid.NewGuid();

        var local = new WorkspaceSnapshot
        {
            Customers =
            [
                new CustomerRecord { Id = sharedCustomerId, Name = "客户A", Notes = "旧备注", UpdatedAtUtc = now.AddMinutes(-10) },
                new CustomerRecord { Id = Guid.NewGuid(), Name = "同名客户", Notes = "Windows 建档", UpdatedAtUtc = now }
            ],
            Records =
            [
                new IssuanceRecord { LicenseId = "win-lic-1", CustomerName = "客户A", LicenseToken = "UGL3.W1" }
            ]
        };

        var incoming = new WorkspaceSnapshot
        {
            Customers =
            [
                new CustomerRecord { Id = sharedCustomerId, Name = "客户A", Notes = "Android 新备注", UpdatedAtUtc = now },
                new CustomerRecord { Id = Guid.NewGuid(), Name = "同名客户", Notes = "Android 建档", UpdatedAtUtc = now }
            ],
            Records =
            [
                new IssuanceRecord { LicenseId = "win-lic-1", CustomerName = "客户A", LicenseToken = "UGL3.W1" },
                new IssuanceRecord { LicenseId = "and-lic-2", CustomerName = "客户A", LicenseToken = "UGL3.A2" }
            ]
        };

        var merged = WorkspaceBackupMerger.Merge(local, incoming);

        Assert.Equal(1, merged.CustomersUpdated); // 同 Id 取较新 UpdatedAtUtc
        Assert.Equal(1, merged.CustomersAdded);
        Assert.Equal(1, merged.CustomersRenamed); // 不同 Id 同名自动改名不覆盖
        Assert.Equal(1, merged.RecordsAdded);     // and-lic-2 新增，win-lic-1 幂等不重复

        Assert.Equal("Android 新备注", merged.Merged.Customers.Single(c => c.Id == sharedCustomerId).Notes);
        Assert.Contains(merged.Merged.Customers, c => c.Name == "同名客户（恢复）");
        Assert.Equal(2, merged.Merged.Records.Count);
    }
}
