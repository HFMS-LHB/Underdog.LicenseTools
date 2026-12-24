using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;

namespace Underdog.LicenseGenerator.Maui.Services;

public sealed record KeyMergeResult(
    IReadOnlyList<KeyRecord> Records,
    int Added,
    int Skipped,
    int Renamed,
    IReadOnlyList<string> RenamedDetails);

/// <summary>
/// 把备份里的密钥记录合并到本机：只新增，绝不覆盖已有记录。
/// 同名且内容完全相同的记录视为重复跳过；同名但内容不同的记录自动改名（“（恢复）”“（恢复 2）”…）。
/// </summary>
public static class KeyBackupMerger
{
    private const string RestoreSuffix = "（恢复）";

    public static KeyMergeResult Merge(IReadOnlyList<KeyRecord> existing, IReadOnlyList<KeyRecord> incoming)
    {
        var records = existing
            .Select(Clone)
            .ToList();

        var added = 0;
        var skipped = 0;
        var renamed = 0;
        var renamedDetails = new List<string>();
        var fallbackName = "恢复的密钥 " + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss");

        foreach (var source in incoming)
        {
            var privateKey = source.PrivateKey?.Trim() ?? string.Empty;
            var publicKey = source.PublicKey?.Trim() ?? string.Empty;
            if (privateKey.Length == 0 && publicKey.Length == 0)
            {
                skipped++;
                continue;
            }

            var name = string.IsNullOrWhiteSpace(source.Name) ? fallbackName : source.Name.Trim();
            var sameName = records.FirstOrDefault(record =>
                string.Equals(record.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));

            if (sameName != null && KeysEqual(sameName, privateKey, publicKey))
            {
                // 同一份备份重复恢复：完全相同的记录不再导入。
                skipped++;
                continue;
            }

            var finalName = name;
            if (sameName != null || NameExists(records, name))
            {
                finalName = MakeUniqueName(name, records);
                renamed++;
                renamedDetails.Add($"{name} → {finalName}");
            }

            var now = DateTimeOffset.UtcNow;
            records.Add(new KeyRecord
            {
                Id = Guid.NewGuid(),
                Name = finalName,
                PrivateKey = privateKey,
                PublicKey = publicKey,
                PublicKeyFingerprint = !string.IsNullOrWhiteSpace(source.PublicKeyFingerprint)
                    ? source.PublicKeyFingerprint
                    : RsaKeyValidator.ComputePublicKeyFingerprint(!string.IsNullOrWhiteSpace(publicKey) ? publicKey : privateKey),
                Notes = source.Notes ?? string.Empty,
                CreatedAtUtc = source.CreatedAtUtc == default ? now : source.CreatedAtUtc,
                UpdatedAtUtc = now,
                IsDeleted = false,
            });
            added++;
        }

        return new KeyMergeResult(records, added, skipped, renamed, renamedDetails);
    }

    private static KeyRecord Clone(KeyRecord source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        PrivateKey = source.PrivateKey,
        PublicKey = source.PublicKey,
        PublicKeyFingerprint = source.PublicKeyFingerprint,
        Notes = source.Notes,
        CreatedAtUtc = source.CreatedAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc,
        IsDeleted = source.IsDeleted,
    };

    private static bool KeysEqual(KeyRecord record, string privateKey, string publicKey)
        => string.Equals(record.PrivateKey?.Trim(), privateKey, StringComparison.Ordinal)
           && string.Equals(record.PublicKey?.Trim(), publicKey, StringComparison.Ordinal);

    private static bool NameExists(IEnumerable<KeyRecord> records, string name)
        => records.Any(record => string.Equals(record.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));

    private static string MakeUniqueName(string name, IReadOnlyList<KeyRecord> records)
    {
        var candidate = name + RestoreSuffix;
        if (!NameExists(records, candidate))
        {
            return candidate;
        }

        for (var index = 2; ; index++)
        {
            candidate = $"{name}（恢复 {index}）";
            if (!NameExists(records, candidate))
            {
                return candidate;
            }
        }
    }
}
