using System.Security.Cryptography;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Services;

public sealed record PemValidationResult(bool IsValid, string? Error = null, int KeySizeBits = 0);

public sealed record KeyRecordValidationResult(bool IsValid, string? Error = null, string? ComputedFingerprint = null);

/// <summary>
/// RSA PEM 合法性校验、公私钥配对验证、私钥派生公钥与 SHA-256 指纹计算。
/// </summary>
public static class RsaKeyValidator
{
    public static PemValidationResult ValidatePrivateKeyPem(string? privateKeyPem)
    {
        if (string.IsNullOrWhiteSpace(privateKeyPem))
        {
            return new PemValidationResult(false, "私钥内容为空。");
        }

        var trimmed = privateKeyPem.Trim();
        if (trimmed.Contains("ENCRYPTED PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
        {
            return new PemValidationResult(false, "暂不支持加密 PKCS#8 私钥，请先解密为未加密 PEM 再导入。");
        }

        if (!trimmed.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
        {
            return new PemValidationResult(false, "私钥格式无效：缺少 PEM 私钥头部（如 BEGIN PRIVATE KEY）。");
        }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(trimmed);
            // 触发私钥参数检查，确保不是误贴的公钥
            _ = rsa.ExportParameters(includePrivateParameters: true);
            return new PemValidationResult(true, null, rsa.KeySize);
        }
        catch (Exception ex)
        {
            return new PemValidationResult(false, $"私钥 PEM 格式无效或已损坏：{ex.Message}");
        }
    }

    public static PemValidationResult ValidatePublicKeyPem(string? publicKeyPem)
    {
        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            return new PemValidationResult(false, "公钥内容为空。");
        }

        var trimmed = publicKeyPem.Trim();
        if (trimmed.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
        {
            return new PemValidationResult(false, "公钥栏检测到私钥文本，请勿将私钥填入公钥区域。");
        }

        if (!trimmed.Contains("PUBLIC KEY", StringComparison.OrdinalIgnoreCase))
        {
            return new PemValidationResult(false, "公钥格式无效：缺少 PEM 公钥头部（如 BEGIN PUBLIC KEY）。");
        }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(trimmed);
            return new PemValidationResult(true, null, rsa.KeySize);
        }
        catch (Exception ex)
        {
            return new PemValidationResult(false, $"公钥 PEM 格式无效或已损坏：{ex.Message}");
        }
    }

    /// <summary>从有效 RSA 私钥 PEM 派生标准 SubjectPublicKeyInfo 公钥 PEM。</summary>
    public static string DerivePublicKeyPem(string privateKeyPem)
    {
        var check = ValidatePrivateKeyPem(privateKeyPem);
        if (!check.IsValid)
        {
            throw new CryptographicException(check.Error ?? "私钥格式无效。");
        }

        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem.Trim());
        return rsa.ExportSubjectPublicKeyInfoPem();
    }

    /// <summary>校验私钥与公钥是否属于同一 RSA 密钥对（严格比对模数 Modulus 与指数 Exponent）。</summary>
    public static bool AreKeysPaired(string privateKeyPem, string publicKeyPem)
    {
        try
        {
            using var privRsa = RSA.Create();
            privRsa.ImportFromPem(privateKeyPem.Trim());
            var privParams = privRsa.ExportParameters(includePrivateParameters: false);

            using var pubRsa = RSA.Create();
            pubRsa.ImportFromPem(publicKeyPem.Trim());
            var pubParams = pubRsa.ExportParameters(includePrivateParameters: false);

            return privParams.Modulus != null
                && pubParams.Modulus != null
                && privParams.Exponent != null
                && pubParams.Exponent != null
                && privParams.Modulus.AsSpan().SequenceEqual(pubParams.Modulus)
                && privParams.Exponent.AsSpan().SequenceEqual(pubParams.Exponent);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 计算公钥 SHA-256 短指纹（前 8 字节，4 组 16 进制，例如 <c>A1B2:C3D4:E5F6:7890</c>）。
    /// 若仅传入私钥 PEM，也会自动基于其公钥 DER 计算一致指纹。
    /// </summary>
    public static string ComputePublicKeyFingerprint(string? publicOrPrivatePem)
    {
        if (string.IsNullOrWhiteSpace(publicOrPrivatePem))
        {
            return string.Empty;
        }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicOrPrivatePem.Trim());
            var spki = rsa.ExportSubjectPublicKeyInfo();
            var hash = SHA256.HashData(spki);
            return $"{hash[0]:X2}{hash[1]:X2}:{hash[2]:X2}{hash[3]:X2}:{hash[4]:X2}{hash[5]:X2}:{hash[6]:X2}{hash[7]:X2}";
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>保存密钥记录前的完整校验：名称非空与去重、至少一项密钥、PEM 语法、公私钥配对。</summary>
    public static KeyRecordValidationResult ValidateKeyRecord(
        string? name,
        string? privateKeyPem,
        string? publicKeyPem,
        IEnumerable<KeyRecord> existingRecords,
        Guid? editingId = null)
    {
        var trimmedName = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return new KeyRecordValidationResult(false, "请填写密钥名称。");
        }

        if (existingRecords.Any(r =>
            !r.IsDeleted
            && r.Id != editingId
            && string.Equals(r.Name.Trim(), trimmedName, StringComparison.OrdinalIgnoreCase)))
        {
            return new KeyRecordValidationResult(false, $"已存在同名密钥「{trimmedName}」，请使用其他名称以防混淆。");
        }

        var hasPriv = !string.IsNullOrWhiteSpace(privateKeyPem);
        var hasPub = !string.IsNullOrWhiteSpace(publicKeyPem);
        if (!hasPriv && !hasPub)
        {
            return new KeyRecordValidationResult(false, "请至少填写私钥或公钥之一。");
        }

        if (hasPriv)
        {
            var privResult = ValidatePrivateKeyPem(privateKeyPem);
            if (!privResult.IsValid)
            {
                return new KeyRecordValidationResult(false, privResult.Error);
            }
        }

        if (hasPub)
        {
            var pubResult = ValidatePublicKeyPem(publicKeyPem);
            if (!pubResult.IsValid)
            {
                return new KeyRecordValidationResult(false, pubResult.Error);
            }
        }

        if (hasPriv && hasPub && !AreKeysPaired(privateKeyPem!, publicKeyPem!))
        {
            return new KeyRecordValidationResult(false, "私钥与公钥不配对，请核对是否误贴了其他密钥的公钥。");
        }

        var fpSource = hasPub ? publicKeyPem : privateKeyPem;
        var fingerprint = ComputePublicKeyFingerprint(fpSource);
        return new KeyRecordValidationResult(true, null, fingerprint);
    }
}
