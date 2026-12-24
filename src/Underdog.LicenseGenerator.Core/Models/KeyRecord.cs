namespace Underdog.LicenseGenerator.Core.Models;

/// <summary>
/// 统一 RSA 密钥记录。内存中保存明文 PEM，落盘时由 <c>ISecretProtector</c> 透明加密私钥。
/// </summary>
public sealed class KeyRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string PrivateKey { get; set; } = string.Empty;

    public string PublicKey { get; set; } = string.Empty;

    /// <summary>公钥 SubjectPublicKeyInfo DER 的 SHA-256 短指纹（形如 A1B2:C3D4:E5F6:7890）。</summary>
    public string PublicKeyFingerprint { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsDeleted { get; set; }
}
