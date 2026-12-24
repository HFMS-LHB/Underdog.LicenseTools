using System.Globalization;
using System.IO.Compression;
using System.Text;
using MiniExcelLibs;

namespace Underdog.LicenseGenerator.Core.Services;

public sealed record IssuedLicenseArtifact(
    int Index,
    string TargetLabel,
    string LicenseId,
    string ProductCode,
    string CustomerName,
    string Scope,
    string LicenseType,
    bool IsPermanent,
    DateTimeOffset StartTimeUtc,
    DateTimeOffset? EndTimeUtc,
    string MachineCode,
    string MachineHash,
    Dictionary<string, string> Claims,
    string LicenseToken);

/// <summary>
/// 授权交付规范命名与多形态打包器（单/合并 .lic、分设备 .zip + manifest.csv、Excel/CSV 结果对照表）。
/// </summary>
public static class LicenseDeliveryPackager
{
    public static string BuildDefaultFileName(
        string? customerName,
        string? productCode,
        string? scope,
        int count,
        string? singleTargetLabel,
        string extension,
        DateTime? date = null)
    {
        var day = (date ?? DateTime.Today).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var parts = new List<string>();

        var primary = !string.IsNullOrWhiteSpace(customerName)
            ? customerName.Trim()
            : (!string.IsNullOrWhiteSpace(productCode) ? productCode.Trim() : "license");
        parts.Add(SanitizeFilePart(primary));

        if (!string.IsNullOrWhiteSpace(customerName) && !string.IsNullOrWhiteSpace(productCode))
        {
            parts.Add(SanitizeFilePart(productCode.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(scope))
        {
            parts.Add(SanitizeFilePart(scope.Trim().ToLowerInvariant()));
        }

        if (count == 1 && !string.IsNullOrWhiteSpace(singleTargetLabel))
        {
            parts.Add(SanitizeFilePart(singleTargetLabel.Trim()));
        }
        else if (count > 1)
        {
            parts.Add($"batch{count}");
        }

        parts.Add(day);
        var ext = extension.StartsWith('.') ? extension : "." + extension;
        return string.Join("_", parts.Where(p => p.Length > 0)) + ext;
    }

    public static string BuildCombinedLicText(IReadOnlyList<IssuedLicenseArtifact> items)
        => string.Join(Environment.NewLine, items.Select(i => i.LicenseToken));

    /// <summary>
    /// 按设备拆分独立 <c>.lic</c> 文件打包为 <c>.zip</c>，并在压缩包根目录附带 UTF-8 BOM 的 <c>manifest.csv</c> 清单。
    /// </summary>
    public static byte[] BuildPerDeviceZipBytes(IReadOnlyList<IssuedLicenseArtifact> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var manifestRows = new List<(IssuedLicenseArtifact Item, string EntryFileName)>(items.Count);

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var entryName = BuildPerDeviceEntryFileName(item, i + 1, usedNames);
                manifestRows.Add((item, entryName));

                var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                writer.Write(item.LicenseToken);
            }

            var manifestEntry = archive.CreateEntry("manifest.csv", CompressionLevel.Optimal);
            using var manifestWriter = new StreamWriter(manifestEntry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            manifestWriter.Write(BuildManifestCsvCore(manifestRows));
        }

        return ms.ToArray();
    }

    /// <summary>生成结果对照清单 Excel（.xlsx）字节流，便于交付回传客户或项目归档。</summary>
    public static byte[] BuildManifestExcelBytes(IReadOnlyList<IssuedLicenseArtifact> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var rows = items.Select((item, idx) => new Dictionary<string, object>
        {
            ["序号"] = idx + 1,
            ["设备标签"] = item.TargetLabel,
            ["授权编号"] = item.LicenseId,
            ["产品标识"] = item.ProductCode,
            ["客户名称"] = item.CustomerName,
            ["授权范围"] = item.Scope,
            ["授权类型"] = item.LicenseType,
            ["起始日期"] = item.StartTimeUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["终止日期"] = item.IsPermanent || !item.EndTimeUtc.HasValue
                ? "永久"
                : item.EndTimeUtc.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["扩展Claims"] = FormatClaimsCompact(item.Claims),
            ["UGM3机器码"] = item.MachineCode,
            ["UGL3授权码"] = item.LicenseToken
        }).ToList();

        using var ms = new MemoryStream();
        MiniExcel.SaveAs(ms, rows, sheetName: "授权签发清单", excelType: ExcelType.XLSX);
        return ms.ToArray();
    }

    public static string BuildManifestCsvText(IReadOnlyList<IssuedLicenseArtifact> items)
    {
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pairs = items.Select((item, idx) => (item, BuildPerDeviceEntryFileName(item, idx + 1, usedNames))).ToList();
        return BuildManifestCsvCore(pairs);
    }

    public static string SanitizeFilePart(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return "item";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input.Trim())
        {
            if (invalid.Contains(ch) || ch is ' ' or '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(ch);
            }
        }

        var cleaned = sb.ToString().Trim('_');
        return cleaned.Length > 48 ? cleaned[..48] : (cleaned.Length == 0 ? "item" : cleaned);
    }

    private static string BuildPerDeviceEntryFileName(IssuedLicenseArtifact item, int seq, HashSet<string> usedNames)
    {
        var labelPart = !string.IsNullOrWhiteSpace(item.TargetLabel)
            ? SanitizeFilePart(item.TargetLabel)
            : $"device_{seq:D3}";
        var shortHash = !string.IsNullOrWhiteSpace(item.MachineHash) && item.MachineHash.Length >= 6
            ? item.MachineHash[..6].ToLowerInvariant()
            : seq.ToString("D3", CultureInfo.InvariantCulture);

        var candidate = $"{labelPart}_{shortHash}.lic";
        var dupIdx = 2;
        while (!usedNames.Add(candidate))
        {
            candidate = $"{labelPart}_{shortHash}_{dupIdx}.lic";
            dupIdx++;
        }

        return candidate;
    }

    private static string BuildManifestCsvCore(IReadOnlyList<(IssuedLicenseArtifact Item, string EntryFileName)> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("序号,设备标签,独立文件名,授权编号,产品标识,客户名称,授权范围,授权类型,起始日期,终止日期,扩展Claims,UGM3机器码,UGL3授权码");

        for (var i = 0; i < rows.Count; i++)
        {
            var (item, fileName) = rows[i];
            var start = item.StartTimeUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var end = item.IsPermanent || !item.EndTimeUtc.HasValue
                ? "永久"
                : item.EndTimeUtc.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            sb.Append(i + 1).Append(',')
                .Append(CsvEscape(item.TargetLabel)).Append(',')
                .Append(CsvEscape(fileName)).Append(',')
                .Append(CsvEscape(item.LicenseId)).Append(',')
                .Append(CsvEscape(item.ProductCode)).Append(',')
                .Append(CsvEscape(item.CustomerName)).Append(',')
                .Append(CsvEscape(item.Scope)).Append(',')
                .Append(CsvEscape(item.LicenseType)).Append(',')
                .Append(CsvEscape(start)).Append(',')
                .Append(CsvEscape(end)).Append(',')
                .Append(CsvEscape(FormatClaimsCompact(item.Claims))).Append(',')
                .Append(CsvEscape(item.MachineCode)).Append(',')
                .Append(CsvEscape(item.LicenseToken))
                .AppendLine();
        }

        return sb.ToString();
    }

    private static string FormatClaimsCompact(Dictionary<string, string>? claims)
        => claims == null || claims.Count == 0
            ? string.Empty
            : string.Join("; ", claims.Select(kv => $"{kv.Key}={kv.Value}"));

    private static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        return value;
    }
}
