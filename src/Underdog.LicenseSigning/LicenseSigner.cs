using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Underdog.LicenseClient;

namespace Underdog.LicenseSigning
{
    /// <summary>
    /// 签发 UGL3 授权的请求参数。
    /// 单机软件仅需填写 <see cref="MachineCode"/> 与有效期（或 <see cref="IsPermanent"/>）；
    /// C/S 项目可额外指定 <see cref="Product"/>、<see cref="Scope"/>（server / device）及 <see cref="Claims"/>。
    /// </summary>
    public sealed class LicenseIssueRequest
    {
        /// <summary>目标机器的 UGM3 机器码（必填）。</summary>
        public string MachineCode { get; set; } = string.Empty;

        /// <summary>产品唯一标识（如 ykPassportSys，可选）。</summary>
        public string Product { get; set; } = string.Empty;

        /// <summary>授权范围，默认 standalone；C/S 架构可用 server / device。</summary>
        public string Scope { get; set; } = LicenseScopes.Standalone;

        /// <summary>授权类型：trial（试用）或 official（正式）。</summary>
        public string Type { get; set; } = LicenseTypes.Official;

        /// <summary>是否永久有效。</summary>
        public bool IsPermanent { get; set; }

        /// <summary>生效时间（UTC），默认当前 UTC 时间。</summary>
        public DateTimeOffset StartTime { get; set; } = DateTimeOffset.UtcNow;

        /// <summary>到期时间（UTC）；<see cref="IsPermanent"/> 为 false 时必填且必须晚于生效时间。</summary>
        public DateTimeOffset? EndTime { get; set; }

        /// <summary>提前预警天数，默认 15 天（0 表示不预警）。</summary>
        public int WarnDays { get; set; } = 15;

        /// <summary>客户名称或标识（可选）。</summary>
        public string? Customer { get; set; }

        /// <summary>自定义扩展键值字典（可选，如 maxDevices、deviceModel、features）。</summary>
        public Dictionary<string, string>? Claims { get; set; }

        /// <summary>可选显式指定授权 ID；为空时自动生成 GUID。</summary>
        public string? LicenseId { get; set; }

        /// <summary>可选显式指定签发时间（UTC）；为空时取当前 UTC 时间。</summary>
        public DateTimeOffset? IssuedAt { get; set; }
    }

    /// <summary>
    /// 厂商侧签名能力（v3）：生成 RSA 密钥对、签发全载荷签名 UGL3 授权、解析授权载荷。
    /// 请勿将私钥分发给客户；客户侧只应引用 Underdog.LicenseClient / Underdog.LicenseCore。
    /// </summary>
    public static class LicenseSigner
    {
        /// <summary>
        /// 生成 RSA 密钥对（SubjectPublicKeyInfo 公钥 PEM + PKCS#8 私钥 PEM）。
        /// </summary>
        /// <param name="keySize">密钥长度，至少 2048 位。</param>
        public static (string publicPem, string privatePem) GenerateKeyPair(int keySize = 2048)
        {
            if (keySize < 2048)
            {
                throw new ArgumentOutOfRangeException(nameof(keySize), "RSA 密钥长度至少为 2048 位。");
            }

            using var rsa = RSA.Create(keySize);
            return (rsa.ExportSubjectPublicKeyInfoPem(), rsa.ExportPkcs8PrivateKeyPem());
        }

        /// <summary>
        /// 签发 UGL3 全载荷 RSA-SHA256 授权码。
        /// </summary>
        public static string IssueLicense(LicenseIssueRequest request, string privateKeyPem)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(privateKeyPem))
            {
                throw new ArgumentException("私钥不能为空。", nameof(privateKeyPem));
            }

            if (!SerialNoFormat.TryParseMachineCode(request.MachineCode, out var machine) || machine == null)
            {
                throw new ArgumentException("机器码格式无效（需要 UGM3 格式）。", nameof(request));
            }

            var startUnix = request.StartTime.ToUniversalTime().ToUnixTimeSeconds();
            long? endUnix = null;
            if (!request.IsPermanent)
            {
                if (!request.EndTime.HasValue)
                {
                    throw new ArgumentException("非永久授权必须指定到期时间。", nameof(request));
                }

                endUnix = request.EndTime.Value.ToUniversalTime().ToUnixTimeSeconds();
                if (endUnix <= startUnix)
                {
                    throw new ArgumentException("授权到期时间必须晚于生效时间。", nameof(request));
                }
            }

            var claims = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (request.Claims != null)
            {
                foreach (var kv in request.Claims)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null)
                    {
                        claims[kv.Key.Trim()] = kv.Value.Trim();
                    }
                }
            }

            var issuedAtUnix = (request.IssuedAt ?? DateTimeOffset.UtcNow).ToUniversalTime().ToUnixTimeSeconds();
            var payload = new LicensePayload
            {
                Ver = 3,
                LicenseId = string.IsNullOrWhiteSpace(request.LicenseId)
                    ? Guid.NewGuid().ToString("N")
                    : request.LicenseId.Trim(),
                Product = request.Product?.Trim() ?? string.Empty,
                Scope = string.IsNullOrWhiteSpace(request.Scope)
                    ? LicenseScopes.Standalone
                    : request.Scope.Trim().ToLowerInvariant(),
                Type = string.IsNullOrWhiteSpace(request.Type)
                    ? LicenseTypes.Official
                    : request.Type.Trim().ToLowerInvariant(),
                IsPermanent = request.IsPermanent,
                IssuedAt = issuedAtUnix,
                StartTime = startUnix,
                EndTime = endUnix,
                WarnDays = Math.Max(0, request.WarnDays),
                Customer = string.IsNullOrWhiteSpace(request.Customer) ? null : request.Customer.Trim(),
                Machine = machine,
                Claims = claims,
            };

            var payloadJson = JsonSerializer.Serialize(payload, SerialNoFormat.JsonOptions);
            var payloadB64 = SerialNoFormat.Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
            var signingInput = "UGL3." + payloadB64;

            using var rsa = RSA.Create();
            rsa.ImportFromPem(privateKeyPem);
            var signatureBytes = rsa.SignData(
                Encoding.UTF8.GetBytes(signingInput),
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            var signatureB64 = SerialNoFormat.Base64UrlEncode(signatureBytes);

            return signingInput + "." + signatureB64;
        }

        /// <summary>
        /// 尝试签发 UGL3 授权码（不抛异常，适合 UI 层调用）。
        /// </summary>
        public static bool TryIssueLicense(
            LicenseIssueRequest request,
            string privateKeyPem,
            out string? licenseToken,
            out string? error)
        {
            try
            {
                licenseToken = IssueLicense(request, privateKeyPem);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                licenseToken = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 解析 UGL3 授权载荷（不验签，便于发证工具加载编辑）。
        /// </summary>
        public static LicensePayload? ParseLicense(string? licenseToken)
            => LicenseCore.TryParsePayload(licenseToken, out var payload) ? payload : null;
    }
}
