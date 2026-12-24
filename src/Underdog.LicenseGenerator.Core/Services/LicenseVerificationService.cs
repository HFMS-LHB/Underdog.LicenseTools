using System.Text;
using System.Text.Json;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseSigning;

namespace Underdog.LicenseGenerator.Core.Services;

public sealed record LicenseReverseParseResult(
    bool Success,
    string? Error,
    int TokenCount,
    LicensePayload? PrimaryPayload,
    IReadOnlyList<string> ReconstructedMachineCodes,
    KeyRecord? MatchedKey,
    bool SignatureVerified);

public sealed record LicenseDetailedVerificationResult(
    bool AllPassed,
    int TotalCount,
    int PassedCount,
    string? ResolvedKeyName,
    bool UsedAutoMatchedKey,
    string SummaryText,
    string ReportText,
    string? Error = null);

/// <summary>
/// 增强验签与授权码反解引擎：
/// - 支持从任意 UGL3 文本反解全部载荷与机器码，自动遍历本机密钥库公钥匹配验签；
/// - 校验报告覆盖：RSA 签名、有效期、Product/Scope 一致性，以及对照目标 UGM3 的硬件因子匹配明细。
/// </summary>
public static class LicenseVerificationService
{
    public static LicenseReverseParseResult ReverseParse(
        string? rawLicenseText,
        string? activePublicKeyPem,
        IReadOnlyList<KeyRecord> savedKeys)
    {
        var tokens = SplitTokens(rawLicenseText);
        if (tokens.Count == 0)
        {
            return new LicenseReverseParseResult(false, "请先粘贴或打开至少一份 UGL3 授权码。", 0, null, Array.Empty<string>(), null, false);
        }

        var primary = LicenseSigner.ParseLicense(tokens[0]);
        if (primary == null)
        {
            return new LicenseReverseParseResult(false, "授权码格式无效（需要 v3 的 UGL3. 载荷格式）。", 0, null, Array.Empty<string>(), null, false);
        }

        // 先用当前公钥尝试，再遍历本机密钥库自动匹配公钥
        KeyRecord? matchedKey = null;
        var verified = false;

        if (!string.IsNullOrWhiteSpace(activePublicKeyPem))
        {
            var check = LicenseCore.VerifySignatureAndMetadata(tokens[0], activePublicKeyPem);
            if (check.SignatureValid)
            {
                verified = true;
                var activeFp = RsaKeyValidator.ComputePublicKeyFingerprint(activePublicKeyPem);
                matchedKey = savedKeys.FirstOrDefault(k =>
                    !k.IsDeleted
                    && !string.IsNullOrEmpty(activeFp)
                    && string.Equals(k.PublicKeyFingerprint, activeFp, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (!verified)
        {
            foreach (var key in savedKeys)
            {
                if (key.IsDeleted || string.IsNullOrWhiteSpace(key.PublicKey))
                {
                    continue;
                }

                var check = LicenseCore.VerifySignatureAndMetadata(tokens[0], key.PublicKey);
                if (check.SignatureValid)
                {
                    verified = true;
                    matchedKey = key;
                    break;
                }
            }
        }

        var codes = new List<string>(tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            var payload = i == 0 ? primary : LicenseSigner.ParseLicense(tokens[i]);
            var encoded = EncodeMachineCode(payload?.Machine);
            if (!string.IsNullOrEmpty(encoded))
            {
                codes.Add(encoded);
            }
        }

        return new LicenseReverseParseResult(true, null, tokens.Count, primary, codes, matchedKey, verified);
    }

    public static LicenseDetailedVerificationResult VerifyDetailed(
        string? rawLicenseText,
        string? explicitPublicKeyPem,
        IReadOnlyList<KeyRecord> savedKeys,
        string? expectedProduct = null,
        string? expectedScope = null,
        string? targetMachineCodesText = null)
    {
        var tokens = SplitTokens(rawLicenseText);
        if (tokens.Count == 0)
        {
            return new LicenseDetailedVerificationResult(
                false, 0, 0, null, false, string.Empty, string.Empty, "请先生成、粘贴或打开至少一份授权码。");
        }

        // 确定验签公钥：优先使用显式公钥，若未配置则自动遍历本机密钥库匹配
        var publicKeyPem = explicitPublicKeyPem?.Trim();
        string? resolvedKeyName = null;
        var usedAutoMatched = false;

        if (!string.IsNullOrWhiteSpace(publicKeyPem))
        {
            var fp = RsaKeyValidator.ComputePublicKeyFingerprint(publicKeyPem);
            resolvedKeyName = savedKeys.FirstOrDefault(k =>
                !k.IsDeleted
                && !string.IsNullOrEmpty(fp)
                && string.Equals(k.PublicKeyFingerprint, fp, StringComparison.OrdinalIgnoreCase))?.Name;

            // 若当前显式公钥验签不通过，顺便检查本机密钥库是否有其他密钥匹配，给出精准提示
            var probe = LicenseCore.VerifySignatureAndMetadata(tokens[0], publicKeyPem);
            if (!probe.SignatureValid)
            {
                var alt = FindMatchingSavedKey(tokens[0], savedKeys);
                if (alt != null)
                {
                    resolvedKeyName = $"{resolvedKeyName ?? "当前公钥"}（注：该授权实际匹配本机密钥「{alt.Name}」）";
                }
            }
        }
        else
        {
            var autoKey = FindMatchingSavedKey(tokens[0], savedKeys);
            if (autoKey != null)
            {
                publicKeyPem = autoKey.PublicKey.Trim();
                resolvedKeyName = autoKey.Name;
                usedAutoMatched = true;
            }
        }

        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            return new LicenseDetailedVerificationResult(
                false,
                tokens.Count,
                0,
                null,
                false,
                string.Empty,
                string.Empty,
                "未配置校验公钥，且本机密钥库中未找到匹配该授权签名的公钥；请先选择或导入公钥。");
        }

        var options = new LicenseValidationOptions
        {
            ExpectedProduct = string.IsNullOrWhiteSpace(expectedProduct) ? null : expectedProduct.Trim(),
            ExpectedScope = string.IsNullOrWhiteSpace(expectedScope) ? null : expectedScope.Trim()
        };

        var targetBatch = MachineCodeBatchParser.Parse(targetMachineCodesText);
        var validTargets = targetBatch.ValidUniqueLines;

        var report = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(resolvedKeyName))
        {
            report.AppendLine(usedAutoMatched
                ? $"[验签公钥] 自动匹配本机密钥：{resolvedKeyName}"
                : $"[验签公钥] {resolvedKeyName}");
        }

        if (options.ExpectedProduct != null || options.ExpectedScope != null)
        {
            report.AppendLine($"[预期核对] 产品={options.ExpectedProduct ?? "(不限)"} · 范围={options.ExpectedScope ?? "(不限)"}");
        }

        if (report.Length > 0)
        {
            report.AppendLine();
        }

        var passedCount = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var check = LicenseCore.VerifySignatureAndMetadata(tokens[i], publicKeyPem, options);
            var hardwarePass = true;
            string? hardwareSection = null;

            if (check.Payload?.Machine != null && validTargets.Count > 0)
            {
                // 单条或多条目标机器码：优先按索引对应，否则搜索任意匹配项
                var (matched, targetLine, matches) = EvaluateHardwareAgainstTargets(check.Payload.Machine, validTargets, i);
                hardwarePass = matched;
                var targetTag = string.IsNullOrEmpty(targetLine.TargetLabel)
                    ? $"目标第 {targetLine.LineNumber} 行"
                    : $"{targetLine.TargetLabel}（第 {targetLine.LineNumber} 行）";
                var detailItems = string.Join("，", matches.Select(m => $"{m.Code}:{(m.Matched ? "✓" : "✗")}"));
                hardwareSection = matched
                    ? $"硬件匹配：✓ 通过（对照 {targetTag}；{detailItems}）"
                    : $"硬件匹配：✗ 不匹配（对照 {targetTag}；{detailItems}）";
            }

            var itemOk = check.IsValid && hardwarePass;
            if (itemOk)
            {
                passedCount++;
            }

            if (tokens.Count > 1)
            {
                report.AppendLine($"=== 第 {i + 1} 份（{(itemOk ? "通过" : "异常")}） ===");
            }

            report.AppendLine(check.ToDisplayString());
            if (!string.IsNullOrEmpty(hardwareSection))
            {
                report.AppendLine(hardwareSection);
            }

            if (i < tokens.Count - 1)
            {
                report.AppendLine();
            }
        }

        var allPassed = passedCount == tokens.Count;
        var summary = allPassed
            ? $"✓ 全部校验通过（共 {tokens.Count} 份{(usedAutoMatched ? $" · 自动匹配公钥「{resolvedKeyName}」" : string.Empty)}{(validTargets.Count > 0 ? " · 含硬件匹配" : string.Empty)}）"
            : $"⚠ 通过 {passedCount} / {tokens.Count} 份，存在异常项";

        return new LicenseDetailedVerificationResult(
            allPassed,
            tokens.Count,
            passedCount,
            resolvedKeyName,
            usedAutoMatched,
            summary,
            report.ToString().TrimEnd());
    }

    public static string? EncodeMachineCode(LicenseMachineInfo? machine)
    {
        if (machine == null || machine.Components == null || machine.Components.Count == 0)
        {
            return null;
        }

        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(machine);
            var b64Url = Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
            var candidate = "UGM3." + b64Url;
            return LicenseCore.GetSerialNoDetail(candidate) != null ? candidate : null;
        }
        catch
        {
            return null;
        }
    }

    private static KeyRecord? FindMatchingSavedKey(string token, IReadOnlyList<KeyRecord> savedKeys)
    {
        foreach (var key in savedKeys)
        {
            if (key.IsDeleted || string.IsNullOrWhiteSpace(key.PublicKey))
            {
                continue;
            }

            var check = LicenseCore.VerifySignatureAndMetadata(token, key.PublicKey);
            if (check.SignatureValid)
            {
                return key;
            }
        }

        return null;
    }

    private static (bool Matched, ParsedMachineCodeLine Target, IReadOnlyList<HardwareMatchResult> Matches)
        EvaluateHardwareAgainstTargets(LicenseMachineInfo expected, IReadOnlyList<ParsedMachineCodeLine> targets, int preferredIndex)
    {
        // 先检查所有目标中是否有完全匹配的（支持乱序批量对照）
        if (preferredIndex < targets.Count)
        {
            var pref = targets[preferredIndex];
            var res = LicenseCore.MatchHardware(expected, pref.MachineCode);
            if (res.HardwareValid)
            {
                return (true, pref, res.Matches);
            }
        }

        foreach (var target in targets)
        {
            var res = LicenseCore.MatchHardware(expected, target.MachineCode);
            if (res.HardwareValid)
            {
                return (true, target, res.Matches);
            }
        }

        var fallbackTarget = preferredIndex < targets.Count ? targets[preferredIndex] : targets[0];
        var fallbackRes = LicenseCore.MatchHardware(expected, fallbackTarget.MachineCode);
        return (fallbackRes.HardwareValid, fallbackTarget, fallbackRes.Matches);
    }

    private static List<string> SplitTokens(string? raw)
        => string.IsNullOrWhiteSpace(raw)
            ? new List<string>()
            : raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();
}
