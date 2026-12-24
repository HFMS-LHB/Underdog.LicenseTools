using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Security;

namespace Underdog.LicenseGenerator.Core.Services;

public sealed class WorkspaceSnapshot
{
    public List<KeyRecord> Keys { get; set; } = new();
    public List<ProductProfile> ProductProfiles { get; set; } = new();
    public List<CustomerRecord> Customers { get; set; } = new();
    public List<IssuanceBatch> Batches { get; set; } = new();
    public List<IssuanceRecord> Records { get; set; } = new();
}

public sealed class WorkspaceBackupDocumentV2
{
    public int FormatVersion { get; set; } = 2;
    public string App { get; set; } = "码上授权";
    public string Source { get; set; } = string.Empty;
    public DateTimeOffset ExportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool IncludesLedger { get; set; } = true;
    public WorkspaceSnapshot Snapshot { get; set; } = new();
}

public sealed class WorkspaceBackupEnvelopeV2
{
    public int FormatVersion { get; set; } = 2;
    public string App { get; set; } = "码上授权";
    public string Source { get; set; } = string.Empty;
    public DateTimeOffset ExportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool Encrypted { get; set; }
    public bool IncludesLedger { get; set; } = true;
    public PasswordEnvelopeCrypto.EncryptedEnvelope? Envelope { get; set; }
    public WorkspaceBackupDocumentV2? Payload { get; set; }
}

public enum BackupFormatKind
{
    Unknown,
    LegacyV1Keys,
    V2Plaintext,
    V2Encrypted
}

public sealed record BackupInspectionResult(
    BackupFormatKind Kind,
    string Source,
    DateTimeOffset? ExportedAtUtc,
    bool IncludesLedger);

/// <summary>
/// WebDAV v2 全量工作区备份编解码器（支持 PBKDF2-SHA256 + AES-256-GCM 端到端加密与旧版 v1 嗅探）。
/// </summary>
public static class WorkspaceBackupCodec
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string SerializeV2(WorkspaceBackupDocumentV2 doc, string? passphrase = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        doc.FormatVersion = 2;

        if (!string.IsNullOrEmpty(passphrase))
        {
            var plainPayloadJson = JsonSerializer.Serialize(doc, JsonOptions);
            var encrypted = PasswordEnvelopeCrypto.Encrypt(plainPayloadJson, passphrase);
            var envelope = new WorkspaceBackupEnvelopeV2
            {
                FormatVersion = 2,
                App = doc.App,
                Source = doc.Source,
                ExportedAtUtc = doc.ExportedAtUtc,
                Encrypted = true,
                IncludesLedger = doc.IncludesLedger,
                Envelope = encrypted,
                Payload = null
            };
            return JsonSerializer.Serialize(envelope, JsonOptions);
        }

        var plainEnvelope = new WorkspaceBackupEnvelopeV2
        {
            FormatVersion = 2,
            App = doc.App,
            Source = doc.Source,
            ExportedAtUtc = doc.ExportedAtUtc,
            Encrypted = false,
            IncludesLedger = doc.IncludesLedger,
            Envelope = null,
            Payload = doc
        };
        return JsonSerializer.Serialize(plainEnvelope, JsonOptions);
    }

    public static BackupInspectionResult Inspect(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new BackupInspectionResult(BackupFormatKind.Unknown, string.Empty, null, false);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                return new BackupInspectionResult(BackupFormatKind.LegacyV1Keys, string.Empty, null, false);
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                return new BackupInspectionResult(BackupFormatKind.Unknown, string.Empty, null, false);
            }

            if (root.TryGetProperty("formatVersion", out var verProp) && verProp.TryGetInt32(out var ver) && ver == 2)
            {
                var encrypted = root.TryGetProperty("encrypted", out var encProp) && encProp.ValueKind == JsonValueKind.True;
                var includesLedger = root.TryGetProperty("includesLedger", out var ledProp) && ledProp.ValueKind == JsonValueKind.True;
                var source = root.TryGetProperty("source", out var srcProp) ? srcProp.GetString() ?? string.Empty : string.Empty;
                DateTimeOffset? exportedAt = root.TryGetProperty("exportedAtUtc", out var dtProp) && dtProp.TryGetDateTimeOffset(out var dto)
                    ? dto
                    : null;

                return new BackupInspectionResult(
                    encrypted ? BackupFormatKind.V2Encrypted : BackupFormatKind.V2Plaintext,
                    source,
                    exportedAt,
                    includesLedger);
            }

            if (root.TryGetProperty("records", out _))
            {
                var source = root.TryGetProperty("source", out var srcProp) ? srcProp.GetString() ?? string.Empty : string.Empty;
                DateTimeOffset? exportedAt = root.TryGetProperty("exportedAtUtc", out var dtProp) && dtProp.TryGetDateTimeOffset(out var dto)
                    ? dto
                    : null;
                return new BackupInspectionResult(BackupFormatKind.LegacyV1Keys, source, exportedAt, false);
            }

            return new BackupInspectionResult(BackupFormatKind.Unknown, string.Empty, null, false);
        }
        catch
        {
            return new BackupInspectionResult(BackupFormatKind.Unknown, string.Empty, null, false);
        }
    }

    public static WorkspaceBackupDocumentV2 DeserializeV2(string json, string? passphrase = null)
    {
        var envelope = JsonSerializer.Deserialize<WorkspaceBackupEnvelopeV2>(json, JsonOptions)
            ?? throw new InvalidDataException("无法解析 v2 备份封装格式。");

        if (envelope.FormatVersion != 2)
        {
            throw new InvalidDataException($"不支持的备份版本：{envelope.FormatVersion}");
        }

        if (envelope.Encrypted)
        {
            if (envelope.Envelope == null)
            {
                throw new InvalidDataException("加密备份缺少密文信封数据。");
            }

            if (string.IsNullOrEmpty(passphrase))
            {
                throw new CryptographicException("该备份已启用口令加密，请输入备份解密口令。");
            }

            var decryptedJson = PasswordEnvelopeCrypto.Decrypt(envelope.Envelope, passphrase);
            return JsonSerializer.Deserialize<WorkspaceBackupDocumentV2>(decryptedJson, JsonOptions)
                ?? throw new InvalidDataException("解密后的工作区备份内容无效。");
        }

        return envelope.Payload ?? throw new InvalidDataException("v2 明文备份缺少有效载荷。");
    }
}

public sealed record WorkspaceMergeResult(
    WorkspaceSnapshot Merged,
    int KeysAdded,
    int KeysUpdated,
    int KeysRenamed,
    int ProfilesAdded,
    int ProfilesUpdated,
    int ProfilesRenamed,
    int CustomersAdded,
    int CustomersUpdated,
    int CustomersRenamed,
    int BatchesAdded,
    int RecordsAdded,
    int RecordsUpdated,
    IReadOnlyList<string> Details)
{
    public int TotalChanges =>
        KeysAdded + KeysUpdated + ProfilesAdded + ProfilesUpdated
        + CustomersAdded + CustomersUpdated + BatchesAdded + RecordsAdded + RecordsUpdated;
}

/// <summary>
/// 跨端无损工作区合并器：
/// - 密钥 / 产品方案 / 客户档案：按 Id 识别更新（较新 UpdatedAtUtc 胜出，含软删除墓碑），不同 Id 同名则不覆盖并自动追加“（恢复）”改名；
/// - 签发台账：按全局唯一 LicenseId 幂等并集写入，永不丢失任一端签发历史。
/// </summary>
public static class WorkspaceBackupMerger
{
    public static WorkspaceMergeResult Merge(WorkspaceSnapshot local, WorkspaceSnapshot incoming)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(incoming);

        var details = new List<string>();
        var merged = new WorkspaceSnapshot();

        // 1. 合并密钥
        var keyList = local.Keys.Select(CloneKey).ToList();
        var (keysAdded, keysUpdated, keysRenamed) = MergeKeys(keyList, incoming.Keys, details);
        merged.Keys = keyList;

        // 2. 合并产品方案
        var profileList = local.ProductProfiles.Select(CloneProfile).ToList();
        var (profilesAdded, profilesUpdated, profilesRenamed) = MergeProfiles(profileList, incoming.ProductProfiles, details);
        merged.ProductProfiles = profileList;

        // 3. 合并客户档案
        var customerList = local.Customers.Select(CloneCustomer).ToList();
        var (customersAdded, customersUpdated, customersRenamed) = MergeCustomers(customerList, incoming.Customers, details);
        merged.Customers = customerList;

        // 4. 合并签发批次
        var batchMap = local.Batches.ToDictionary(b => b.Id);
        var batchesAdded = 0;
        foreach (var src in incoming.Batches)
        {
            if (batchMap.TryGetValue(src.Id, out var existing))
            {
                if (src.UpdatedAtUtc > existing.UpdatedAtUtc)
                {
                    batchMap[src.Id] = src;
                }
            }
            else
            {
                batchMap[src.Id] = src;
                batchesAdded++;
            }
        }
        merged.Batches = batchMap.Values.ToList();

        // 5. 合并签发台账（按 LicenseId 幂等并集）
        var recordMap = new Dictionary<string, IssuanceRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in local.Records)
        {
            if (!string.IsNullOrWhiteSpace(r.LicenseId))
            {
                recordMap[r.LicenseId] = r;
            }
        }

        var recordsAdded = 0;
        var recordsUpdated = 0;
        foreach (var src in incoming.Records)
        {
            if (string.IsNullOrWhiteSpace(src.LicenseId))
            {
                continue;
            }

            if (recordMap.TryGetValue(src.LicenseId, out var existing))
            {
                if (src.UpdatedAtUtc > existing.UpdatedAtUtc && src.IsDeleted != existing.IsDeleted)
                {
                    recordMap[src.LicenseId] = src;
                    recordsUpdated++;
                }
            }
            else
            {
                recordMap[src.LicenseId] = src;
                recordsAdded++;
            }
        }
        merged.Records = recordMap.Values.ToList();

        return new WorkspaceMergeResult(
            merged,
            keysAdded,
            keysUpdated,
            keysRenamed,
            profilesAdded,
            profilesUpdated,
            profilesRenamed,
            customersAdded,
            customersUpdated,
            customersRenamed,
            batchesAdded,
            recordsAdded,
            recordsUpdated,
            details);
    }

    private static (int Added, int Updated, int Renamed) MergeKeys(
        List<KeyRecord> target,
        IReadOnlyList<KeyRecord> incoming,
        List<string> details)
    {
        int added = 0, updated = 0, renamed = 0;
        foreach (var src in incoming)
        {
            var priv = src.PrivateKey?.Trim() ?? string.Empty;
            var pub = src.PublicKey?.Trim() ?? string.Empty;
            if (priv.Length == 0 && pub.Length == 0 && !src.IsDeleted)
            {
                continue;
            }

            var byId = target.FirstOrDefault(k => k.Id == src.Id);
            if (byId != null)
            {
                if (src.UpdatedAtUtc > byId.UpdatedAtUtc)
                {
                    target.Remove(byId);
                    target.Add(CloneKey(src));
                    updated++;
                }
                continue;
            }

            if (src.IsDeleted)
            {
                continue;
            }

            // 内容完全一致则视为同密钥去重跳过
            if (target.Any(k => !k.IsDeleted
                && string.Equals(k.PrivateKey.Trim(), priv, StringComparison.Ordinal)
                && string.Equals(k.PublicKey.Trim(), pub, StringComparison.Ordinal)))
            {
                continue;
            }

            var copy = CloneKey(src);
            var origName = string.IsNullOrWhiteSpace(copy.Name) ? "恢复的密钥" : copy.Name.Trim();
            if (target.Any(k => !k.IsDeleted && string.Equals(k.Name.Trim(), origName, StringComparison.OrdinalIgnoreCase)))
            {
                copy.Name = MakeUniqueName(origName, target.Where(k => !k.IsDeleted).Select(k => k.Name));
                renamed++;
                details.Add($"密钥改名：{origName} → {copy.Name}");
            }

            if (string.IsNullOrWhiteSpace(copy.PublicKeyFingerprint))
            {
                copy.PublicKeyFingerprint = RsaKeyValidator.ComputePublicKeyFingerprint(!string.IsNullOrEmpty(pub) ? pub : priv);
            }

            target.Add(copy);
            added++;
        }

        return (added, updated, renamed);
    }

    private static (int Added, int Updated, int Renamed) MergeProfiles(
        List<ProductProfile> target,
        IReadOnlyList<ProductProfile> incoming,
        List<string> details)
    {
        int added = 0, updated = 0, renamed = 0;
        foreach (var src in incoming)
        {
            var byId = target.FirstOrDefault(p => p.Id == src.Id);
            if (byId != null)
            {
                if (src.UpdatedAtUtc > byId.UpdatedAtUtc)
                {
                    target.Remove(byId);
                    target.Add(CloneProfile(src));
                    updated++;
                }
                continue;
            }

            if (src.IsDeleted)
            {
                continue;
            }

            var copy = CloneProfile(src);
            var origName = string.IsNullOrWhiteSpace(copy.Name) ? "恢复的产品方案" : copy.Name.Trim();
            if (target.Any(p => !p.IsDeleted && string.Equals(p.Name.Trim(), origName, StringComparison.OrdinalIgnoreCase)))
            {
                copy.Name = MakeUniqueName(origName, target.Where(p => !p.IsDeleted).Select(p => p.Name));
                renamed++;
                details.Add($"方案改名：{origName} → {copy.Name}");
            }

            target.Add(copy);
            added++;
        }

        return (added, updated, renamed);
    }

    private static (int Added, int Updated, int Renamed) MergeCustomers(
        List<CustomerRecord> target,
        IReadOnlyList<CustomerRecord> incoming,
        List<string> details)
    {
        int added = 0, updated = 0, renamed = 0;
        foreach (var src in incoming)
        {
            var byId = target.FirstOrDefault(c => c.Id == src.Id);
            if (byId != null)
            {
                if (src.UpdatedAtUtc > byId.UpdatedAtUtc)
                {
                    target.Remove(byId);
                    target.Add(CloneCustomer(src));
                    updated++;
                }
                continue;
            }

            if (src.IsDeleted)
            {
                continue;
            }

            var copy = CloneCustomer(src);
            var origName = string.IsNullOrWhiteSpace(copy.Name) ? "恢复的客户" : copy.Name.Trim();
            if (target.Any(c => !c.IsDeleted && string.Equals(c.Name.Trim(), origName, StringComparison.OrdinalIgnoreCase)))
            {
                copy.Name = MakeUniqueName(origName, target.Where(c => !c.IsDeleted).Select(c => c.Name));
                renamed++;
                details.Add($"客户改名：{origName} → {copy.Name}");
            }

            target.Add(copy);
            added++;
        }

        return (added, updated, renamed);
    }

    private static string MakeUniqueName(string baseName, IEnumerable<string> existingNames)
    {
        var set = new HashSet<string>(existingNames.Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
        var candidate = baseName + "（恢复）";
        var idx = 2;
        while (set.Contains(candidate))
        {
            candidate = $"{baseName}（恢复 {idx}）";
            idx++;
        }

        return candidate;
    }

    private static KeyRecord CloneKey(KeyRecord s) => new()
    {
        Id = s.Id,
        Name = s.Name,
        PrivateKey = s.PrivateKey,
        PublicKey = s.PublicKey,
        PublicKeyFingerprint = s.PublicKeyFingerprint,
        Notes = s.Notes,
        CreatedAtUtc = s.CreatedAtUtc,
        UpdatedAtUtc = s.UpdatedAtUtc,
        IsDeleted = s.IsDeleted
    };

    private static ProductProfile CloneProfile(ProductProfile s) => new()
    {
        Id = s.Id,
        Name = s.Name,
        ProductCode = s.ProductCode,
        DefaultKeyId = s.DefaultKeyId,
        ScopePresets = new Dictionary<string, ScopePreset>(s.ScopePresets ?? new(), StringComparer.OrdinalIgnoreCase),
        ImportMappings = s.ImportMappings?.ToList() ?? new(),
        Notes = s.Notes,
        CreatedAtUtc = s.CreatedAtUtc,
        UpdatedAtUtc = s.UpdatedAtUtc,
        IsDeleted = s.IsDeleted
    };

    private static CustomerRecord CloneCustomer(CustomerRecord s) => new()
    {
        Id = s.Id,
        Name = s.Name,
        Contact = s.Contact,
        Notes = s.Notes,
        DefaultClaims = new Dictionary<string, string>(s.DefaultClaims ?? new(), StringComparer.OrdinalIgnoreCase),
        CreatedAtUtc = s.CreatedAtUtc,
        UpdatedAtUtc = s.UpdatedAtUtc,
        IsDeleted = s.IsDeleted
    };
}
