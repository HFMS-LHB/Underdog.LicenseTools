using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using NETCore.Encrypt;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 与平台无关的授权核心能力，可在 Windows、Android（MAUI）等环境使用。
    /// 不包含任何 WMI、注册表或 Win32 API。
    /// </summary>
    public static class LicenseCore
    {
        /// <summary>
        /// 读取机器码中记录的硬件组成和值。
        /// </summary>
        public static SerialNoDetail? GetSerialNoDetail(string serialNo)
        {
            try
            {
                var parts = SerialNoFormat.TryParseSerialNo(serialNo);
                if (parts == null
                    || !SerialNoFormat.TryParsePayload(parts.Payload, out var payload)
                    || payload == null)
                {
                    return null;
                }

                return new SerialNoDetail(serialNo, payload.Components, payload.RequiredMatchCount);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 校验授权文件的签名和授权时间，不校验硬件。
        /// 适合在“授权签发工具”所在的机器上检查授权文件是否由正确私钥签发、时间是否有效。
        /// 真正的硬件绑定校验仍应在目标机器上用 LicenseClient 完成。
        /// </summary>
        public static LicenseCheckResult VerifySignatureAndTime(string license, string publicKey)
        {
            try
            {
                var lic = Convert.FromBase64String(license);
                if (lic.Length < 52)
                {
                    return LicenseCheckResult.Failure("授权码长度不足。");
                }

                var dataCount = BitConverter.ToInt16(lic, 48);
                if (dataCount <= 0 || 50 + dataCount + 2 > lic.Length)
                {
                    return LicenseCheckResult.Failure("机器码长度无效。");
                }

                var signCount = BitConverter.ToInt16(lic, 50 + dataCount);
                if (signCount <= 0 || 50 + dataCount + 2 + signCount > lic.Length)
                {
                    return LicenseCheckResult.Failure("签名长度无效。");
                }

                var snBase64 = Convert.ToBase64String(lic, 0, 50 + dataCount);
                var signBase64 = Convert.ToBase64String(lic, 50 + dataCount + 2, signCount);
                var timeOffset = 50 + dataCount + 2 + signCount;
                if (timeOffset >= lic.Length)
                {
                    return LicenseCheckResult.Failure("缺少授权时间。");
                }

                var timeBytes = new byte[lic.Length - timeOffset];
                Buffer.BlockCopy(lic, timeOffset, timeBytes, 0, timeBytes.Length);

                if (!VerifySignature(snBase64, signBase64, publicKey))
                {
                    return LicenseCheckResult.Failure("签名验证失败。");
                }

                var serialNoParts = SerialNoFormat.TryParseSerialNo(snBase64);
                if (serialNoParts == null)
                {
                    return LicenseCheckResult.Failure("机器码格式错误。");
                }

                var detail = GetSerialNoDetail(snBase64);

                var decrypted = EncryptProvider.AESDecrypt(
                    Convert.ToBase64String(timeBytes),
                    serialNoParts.Key,
                    serialNoParts.Iv);
                var values = decrypted.Split('|');
                if (values.Length != 3
                    || !long.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var startUnix)
                    || !long.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var endUnix)
                    || !long.TryParse(values[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lastUnix))
                {
                    return LicenseCheckResult.Failure("授权时间格式错误。");
                }

                DateTimeOffset startTime;
                DateTimeOffset endTime;
                DateTimeOffset lastTime;
                try
                {
                    startTime = DateTimeOffset.FromUnixTimeSeconds(startUnix);
                    endTime = DateTimeOffset.FromUnixTimeSeconds(endUnix);
                    lastTime = DateTimeOffset.FromUnixTimeSeconds(lastUnix);
                }
                catch (ArgumentOutOfRangeException)
                {
                    return LicenseCheckResult.Failure("授权时间超出有效范围。");
                }

                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                string? timeError = null;
                if (endUnix <= startUnix)
                {
                    timeError = "授权时间范围无效。";
                }
                else if (now < startUnix)
                {
                    timeError = "授权尚未开始。";
                }
                else if (now >= endUnix)
                {
                    timeError = "授权已过期。";
                }
                else if (now <= lastUnix)
                {
                    timeError = "系统时间早于上次验证时间。";
                }

                return new LicenseCheckResult
                {
                    SignatureValid = true,
                    TimeValid = timeError == null,
                    Error = timeError,
                    SerialNoDetail = detail,
                    StartTime = startTime,
                    EndTime = endTime,
                    LastVerifyTime = lastTime,
                };
            }
            catch (Exception)
            {
                return LicenseCheckResult.Failure("授权文件格式错误。");
            }
        }

        private static bool VerifySignature(string content, string signature, string publicKey)
        {
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportFromPem(publicKey);
                return rsa.VerifyData(
                    Encoding.UTF8.GetBytes(content),
                    Convert.FromBase64String(signature),
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// 仅校验签名和时间的授权检查结果，不包含硬件比对。
    /// </summary>
    public sealed class LicenseCheckResult
    {
        public bool SignatureValid { get; init; }

        public bool TimeValid { get; init; }

        public bool IsValid => SignatureValid && TimeValid;

        public string? Error { get; init; }

        public SerialNoDetail? SerialNoDetail { get; init; }

        public DateTimeOffset? StartTime { get; init; }

        public DateTimeOffset? EndTime { get; init; }

        public DateTimeOffset? LastVerifyTime { get; init; }

        public string ToDisplayString()
        {
            var builder = new StringBuilder();
            builder.AppendLine(IsValid ? "授权结果: 有效（签名/时间）" : "授权结果: 无效");
            if (!string.IsNullOrEmpty(Error))
            {
                builder.AppendLine("原因: " + Error);
            }

            builder.AppendLine($"签名: {(SignatureValid ? "通过" : "未通过")}");

            if (SerialNoDetail != null)
            {
                builder.AppendLine(SerialNoDetail.ToDisplayString());
            }

            if (StartTime.HasValue && EndTime.HasValue)
            {
                builder.AppendLine(
                    $"授权时间: {FormatTime(StartTime.Value)} ~ {FormatTime(EndTime.Value)}");
            }

            if (LastVerifyTime.HasValue)
            {
                builder.AppendLine($"上次验证: {FormatTime(LastVerifyTime.Value)}");
            }

            builder.AppendLine("说明: 这里只校验签名和时间；硬件绑定需要在目标机器上验证。");
            return builder.ToString().TrimEnd();
        }

        internal static LicenseCheckResult Failure(string error)
            => new() { SignatureValid = false, TimeValid = false, Error = error };

        private static string FormatTime(DateTimeOffset value)
            => value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz");
    }
}
