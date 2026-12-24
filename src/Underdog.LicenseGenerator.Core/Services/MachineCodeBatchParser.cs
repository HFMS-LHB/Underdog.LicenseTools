using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Underdog.LicenseClient;

namespace Underdog.LicenseGenerator.Core.Services;

public sealed record ParsedMachineCodeLine(
    int LineNumber,
    string RawLine,
    string TargetLabel,
    string MachineCode,
    bool IsValid,
    SerialNoDetail? Detail,
    string MachineHash,
    bool IsDuplicate,
    int? DuplicateOfLineNumber,
    string? Error);

public sealed record MachineCodeBatchParseResult(
    IReadOnlyList<ParsedMachineCodeLine> Lines,
    IReadOnlyList<ParsedMachineCodeLine> ValidUniqueLines,
    IReadOnlyList<ParsedMachineCodeLine> DuplicateLines,
    IReadOnlyList<ParsedMachineCodeLine> InvalidLines)
{
    public int TotalNonEmptyCount => Lines.Count;
    public int ValidCount => Lines.Count(l => l.IsValid);
    public int DuplicateCount => DuplicateLines.Count;
    public int InvalidCount => InvalidLines.Count;
}

/// <summary>
/// 多行机器码解析器：
/// 1) 保留编辑器真实 1-based 行号（不因空行错位）；
/// 2) 支持纯 <c>UGM3...</c> 以及 <c>设备标签,UGM3...</c> / <c>设备标签\tUGM3...</c>；
/// 3) 检测重复机器码并计算规范化硬件哈希（<c>MachineHash</c>）供台账聚合。
/// </summary>
public static class MachineCodeBatchParser
{
    public static MachineCodeBatchParseResult Parse(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return new MachineCodeBatchParseResult(
                Array.Empty<ParsedMachineCodeLine>(),
                Array.Empty<ParsedMachineCodeLine>(),
                Array.Empty<ParsedMachineCodeLine>(),
                Array.Empty<ParsedMachineCodeLine>());
        }

        var normalized = rawText.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);
        var rawLines = normalized.Split('\n');

        var parsed = new List<ParsedMachineCodeLine>();
        var validUnique = new List<ParsedMachineCodeLine>();
        var duplicates = new List<ParsedMachineCodeLine>();
        var invalid = new List<ParsedMachineCodeLine>();
        var seenByCode = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < rawLines.Length; i++)
        {
            var lineNumber = i + 1;
            var trimmed = rawLines[i].Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }

            var (label, code) = SplitLabelAndCode(trimmed);
            var detail = LicenseCore.GetSerialNoDetail(code);
            if (detail == null)
            {
                var bad = new ParsedMachineCodeLine(
                    lineNumber,
                    trimmed,
                    label,
                    code,
                    IsValid: false,
                    Detail: null,
                    MachineHash: string.Empty,
                    IsDuplicate: false,
                    DuplicateOfLineNumber: null,
                    Error: $"第 {lineNumber} 行：机器码格式无效，需以 UGM3. 开头且载荷完整。");
                parsed.Add(bad);
                invalid.Add(bad);
                continue;
            }

            var hash = ComputeMachineHash(detail.MachineInfo);
            var isDup = seenByCode.TryGetValue(code, out var firstLine);
            if (!isDup)
            {
                seenByCode[code] = lineNumber;
            }

            var item = new ParsedMachineCodeLine(
                lineNumber,
                trimmed,
                label,
                code,
                IsValid: true,
                Detail: detail,
                MachineHash: hash,
                IsDuplicate: isDup,
                DuplicateOfLineNumber: isDup ? firstLine : null,
                Error: null);

            parsed.Add(item);
            if (isDup)
            {
                duplicates.Add(item);
            }
            else
            {
                validUnique.Add(item);
            }
        }

        return new MachineCodeBatchParseResult(parsed, validUnique, duplicates, invalid);
    }

    /// <summary>移除重复机器码行（保留首次出现及无效行供用户继续修正）。</summary>
    public static string DeduplicateText(string? rawText)
    {
        var result = Parse(rawText);
        if (result.Lines.Count == 0)
        {
            return string.Empty;
        }

        var kept = result.Lines
            .Where(l => !l.IsDuplicate)
            .Select(l => l.RawLine);

        return string.Join(Environment.NewLine, kept);
    }

    /// <summary>计算规范化硬件组件指纹哈希（SHA-256 前 16 字节大写 Hex），与组件顺序无关。</summary>
    public static string ComputeMachineHash(LicenseMachineInfo? machineInfo)
    {
        if (machineInfo == null || machineInfo.Components == null || machineInfo.Components.Count == 0)
        {
            return string.Empty;
        }

        var sorted = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in machineInfo.Components)
        {
            sorted[kv.Key.Trim().ToUpperInvariant()] = (kv.Value ?? string.Empty).Trim();
        }

        var canonicalJson = JsonSerializer.Serialize(sorted);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return Convert.ToHexString(hash.AsSpan(0, 16));
    }

    private static (string Label, string Code) SplitLabelAndCode(string trimmedLine)
    {
        if (trimmedLine.StartsWith("UGM3.", StringComparison.Ordinal))
        {
            return (string.Empty, trimmedLine);
        }

        var idx = trimmedLine.IndexOf("UGM3.", StringComparison.Ordinal);
        if (idx > 0)
        {
            var rawPrefix = trimmedLine[..idx];
            if (rawPrefix.Contains('\t'))
            {
                var label = rawPrefix.TrimEnd(' ', '\t');
                var code = trimmedLine[idx..].Trim();
                return (label, code);
            }

            var prefix = rawPrefix.TrimEnd();
            if (prefix.EndsWith(',') || prefix.EndsWith('|') || prefix.EndsWith(';') || prefix.EndsWith(':'))
            {
                var label = prefix[..^1].Trim();
                var code = trimmedLine[idx..].Trim();
                return (label, code);
            }
        }

        return (string.Empty, trimmedLine);
    }
}
