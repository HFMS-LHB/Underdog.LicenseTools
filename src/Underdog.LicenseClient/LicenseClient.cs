using NETCore.Encrypt;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 离线授权客户端 API：生成机器码、校验授权文件、更新验证时间。
    /// </summary>
    public class LicenseClient
    {
        /// <summary>
        /// 根据本机硬件生成机器序列号（机器码），使用默认硬件组合：
        /// 主板 UUID、整机序列号、主板序列号、BIOS 序列号、CPU 序列号。
        /// </summary>
        /// <returns>机器码；生成失败时返回空字符串。</returns>
        public static string GenSerialNo()
            => GenSerialNo(OperatingSystem.IsLinux() ? HardwareOptions.LinuxDefault : HardwareOptions.Default);

        /// <summary>
        /// 根据本机硬件和指定选项生成机器码。机器码内部会记录本次实际参与生成的硬件项，
        /// 因此校验时不需要再传一次选项。
        /// </summary>
        /// <param name="options">硬件选项。</param>
        /// <returns>机器码；生成失败时返回空字符串。</returns>
        public static string GenSerialNo(HardwareOptions options)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(options);
                return GenSerialNoCore(options, new HardwareCollector());
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        internal static string GenSerialNoCore(HardwareOptions options, HardwareCollector collector)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(collector);

            var collected = collector.Collect(options);
            var available = collected.Where(c => c.IsAvailable).ToList();
            if (available.Count == 0)
            {
                throw new InvalidOperationException("没有采集到任何有效硬件。");
            }

            var payload = SerialNoFormat.BuildPayload(available, options.RequiredMatchCount);
            var (key, iv) = SerialNoFormat.DeriveKey(payload);
            return SerialNoFormat.BuildSerialNo(payload, key, iv);
        }

        /// <summary>
        /// 读取机器码中记录的硬件组成和值。
        /// </summary>
        /// <param name="serialNo">机器码。</param>
        /// <returns>机器码详情；格式错误或不是当前格式时返回 null。</returns>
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

                return new SerialNoDetail(
                    serialNo,
                    payload.Components,
                    payload.RequiredMatchCount);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 采集本机硬件信息，用于在界面上展示每项当前值和可用性。
        /// </summary>
        /// <param name="options">要采集的硬件项；为 null 时使用默认组合。</param>
        public static IReadOnlyList<HardwareComponentValue> GetMachineInfo(HardwareOptions? options = null)
        {
            try
            {
                return new HardwareCollector().Collect(
                    options ?? (OperatingSystem.IsLinux() ? HardwareOptions.LinuxDefault : HardwareOptions.Default));
            }
            catch (Exception)
            {
                return Array.Empty<HardwareComponentValue>();
            }
        }

        /// <summary>
        /// 校验授权文件。
        /// </summary>
        /// <param name="license">授权码。</param>
        /// <param name="publicKey">RSA 公钥（PEM）。</param>
        /// <returns>授权是否有效。</returns>
        public static bool VerifyLicense(string license, string publicKey)
            => VerifyLicenseDetail(license, publicKey).IsValid;

        /// <summary>
        /// 校验授权文件并返回详细结果（签名、逐项硬件比对、授权时间），
        /// 便于定位“机器码不一致”或“授权无效”的具体原因。
        /// </summary>
        /// <param name="license">授权码。</param>
        /// <param name="publicKey">RSA 公钥（PEM）。</param>
        public static LicenseVerificationResult VerifyLicenseDetail(string license, string publicKey)
        {
            try
            {
                IHardwareValueProvider provider;
                if (OperatingSystem.IsWindows())
                {
                    provider = WmiHardwareProvider.Instance;
                }
                else if (OperatingSystem.IsLinux())
                {
                    provider = LinuxHardwareProvider.Instance;
                }
                else
                {
                    return LicenseVerificationResult.Invalid("当前平台不支持授权校验（仅支持 Windows / Linux）。");
                }

                return VerifyLicenseDetailCore(
                    license,
                    publicKey,
                    provider);
            }
            catch (Exception)
            {
                return LicenseVerificationResult.Invalid("授权文件格式错误。");
            }
        }

        internal static LicenseVerificationResult VerifyLicenseDetailCore(
            string license,
            string publicKey,
            IHardwareValueProvider provider)
        {
            ArgumentNullException.ThrowIfNull(provider);

            if (!TryParseLicense(license, out var licenseParts, out var parseError) || licenseParts == null)
            {
                return LicenseVerificationResult.Invalid(parseError ?? "授权文件格式错误。");
            }

            // 先验签，确保机器码内容（包括硬件组成和值）没有被篡改。
            if (!VerifySign(licenseParts.SnBase64, licenseParts.SignBase64, publicKey))
            {
                return LicenseVerificationResult.Invalid("签名验证失败。");
            }

            var serialNoParts = SerialNoFormat.TryParseSerialNo(licenseParts.SnBase64);
            if (serialNoParts == null)
            {
                return LicenseVerificationResult.Invalid("机器码格式错误。");
            }

            if (!SerialNoFormat.TryParsePayload(serialNoParts.Payload, out var payload) || payload == null)
            {
                return LicenseVerificationResult.Invalid("机器码格式不受支持。");
            }

            var matches = new List<HardwareMatchResult>(payload.Components.Count);
            foreach (var expected in payload.Components)
            {
                var actual = provider.Read(expected.Component);
                matches.Add(new HardwareMatchResult(expected, actual));
            }

            var matched = matches.Count(m => m.Matched);
            var hardwareValid = payload.Components.Count > 0
                && matched >= payload.EffectiveRequiredMatchCount;
            IReadOnlyList<HardwareMatchResult> hardwareMatches = matches;

            if (!TryDecryptTimes(
                    serialNoParts,
                    licenseParts.TimeBytes,
                    out var startUnix,
                    out var endUnix,
                    out var lastUnix,
                    out var timeError))
            {
                return BuildResult(
                    isValid: false,
                    error: timeError,
                    signatureValid: true,
                    hardwareValid: hardwareValid,
                    timeValid: false,
                    serialNo: licenseParts.SnBase64,
                    hardwareMatches: hardwareMatches,
                    payload: payload,
                    startUnix: null,
                    endUnix: null,
                    lastUnix: null);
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
                return BuildResult(
                    isValid: false,
                    error: "授权时间超出有效范围。",
                    signatureValid: true,
                    hardwareValid: hardwareValid,
                    timeValid: false,
                    serialNo: licenseParts.SnBase64,
                    hardwareMatches: hardwareMatches,
                    payload: payload,
                    startUnix: null,
                    endUnix: null,
                    lastUnix: null);
            }

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var timeFailure = GetTimeFailure(now, startUnix, endUnix, lastUnix);
            var timeValid = timeFailure == null;

            var errors = new List<string>();
            if (!hardwareValid)
            {
                errors.Add("硬件信息不匹配。");
            }

            if (timeFailure != null)
            {
                errors.Add(timeFailure);
            }

            var error = errors.Count == 0 ? null : string.Join(" ", errors);
            return BuildResult(
                isValid: hardwareValid && timeValid,
                error: error,
                signatureValid: true,
                hardwareValid: hardwareValid,
                timeValid: timeValid,
                serialNo: licenseParts.SnBase64,
                hardwareMatches: hardwareMatches,
                payload: payload,
                startUnix: startTime.ToUnixTimeSeconds(),
                endUnix: endTime.ToUnixTimeSeconds(),
                lastUnix: lastTime.ToUnixTimeSeconds());
        }

        /// <summary>
        /// 更新验证时间。授权文件中的时间只能递增，用于防止通过回拨系统时间重复使用旧授权。
        /// </summary>
        /// <param name="license">授权码。</param>
        /// <param name="path">保存授权码的文件路径。</param>
        /// <returns>是否更新成功。</returns>
        public static bool UpdateVerifyTime(string license, string path)
        {
            try
            {
                var lic = Convert.FromBase64String(license);
                var now = BitConverter.GetBytes(new DateTimeOffset(DateTime.UtcNow).ToUnixTimeSeconds());
                var dataCnt = BitConverter.ToInt16(lic, 48);
                var aesKey = lic.Skip(0).Take(32).ToArray();
                var aesIV = lic.Skip(32).Take(16).ToArray();
                var signCnt = BitConverter.ToInt16(lic, 50 + dataCnt);
                var times = lic.Skip(48 + 2 + dataCnt + 2 + signCnt).ToArray();

                var timesStr = Convert.ToBase64String(times);
                var key = Encoding.UTF8.GetString(aesKey);
                var iv = Encoding.UTF8.GetString(aesIV);
                var decryptTimeStrs = EncryptProvider.AESDecrypt(timesStr, key, iv).Split('|');

                var nowTime = BitConverter.ToInt64(now, 0);
                var lastTime = Convert.ToInt64(decryptTimeStrs[2], CultureInfo.InvariantCulture);

                // 时间只能递增
                if (lastTime >= nowTime)
                {
                    return true;
                }

                decryptTimeStrs[2] = nowTime.ToString(CultureInfo.InvariantCulture);

                var encryptInfo = EncryptProvider.AESEncrypt(string.Join("|", decryptTimeStrs), key, iv);
                var encrypted = Convert.FromBase64String(encryptInfo);

                var timeStartPoint = 48 + 2 + dataCnt + 2 + signCnt;
                var newLicense = new byte[timeStartPoint + encrypted.Length];
                Buffer.BlockCopy(lic, 0, newLicense, 0, timeStartPoint);
                Buffer.BlockCopy(encrypted, 0, newLicense, timeStartPoint, encrypted.Length);

                license = Convert.ToBase64String(newLicense);
                File.WriteAllText(path, license, Encoding.UTF8);

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 验证授权，并在成功后同时更新授权文件和独立状态文件中的“上次验证时间”。
        /// 任一步失败都会返回无效结果，调用方应拒绝继续使用。
        /// </summary>
        /// <param name="license">授权码。</param>
        /// <param name="publicKey">RSA 公钥（PEM）。</param>
        /// <param name="licensePath">授权文件路径；必须有写权限。</param>
        /// <param name="statePath">
        /// 独立状态文件路径；为空时使用 licensePath + ".state"。
        /// 建议放在 ProgramData/应用数据目录，与授权文件分开存放。
        /// </param>
        /// <returns>验证结果；状态更新失败时返回无效结果。</returns>
        public static LicenseVerificationResult VerifyAndUpdate(
            string license,
            string publicKey,
            string licensePath,
            string? statePath = null)
        {
            if (string.IsNullOrWhiteSpace(licensePath))
            {
                return LicenseVerificationResult.Invalid("授权文件路径不能为空。");
            }

            var result = VerifyLicenseDetail(license, publicKey);
            if (!result.IsValid)
            {
                return result;
            }

            var effectiveStatePath = string.IsNullOrWhiteSpace(statePath)
                ? licensePath + ".state"
                : statePath;

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            long? stateLast;
            try
            {
                stateLast = VerifyStateStore.Load(effectiveStatePath);
            }
            catch (Exception ex)
            {
                return LicenseVerificationResult.Invalid("授权状态文件损坏：" + ex.Message);
            }

            if (stateLast.HasValue && now <= stateLast.Value)
            {
                return LicenseVerificationResult.Invalid("系统时间早于上次验证时间。");
            }

            if (!UpdateVerifyTime(license, licensePath))
            {
                return LicenseVerificationResult.Invalid("无法写入授权文件，请检查文件是否可写。");
            }

            try
            {
                VerifyStateStore.Save(effectiveStatePath, now);
            }
            catch (Exception ex)
            {
                return LicenseVerificationResult.Invalid("无法写入授权状态文件：" + ex.Message);
            }

            return result;
        }

        private static LicenseVerificationResult BuildResult(
            bool isValid,
            string? error,
            bool signatureValid,
            bool hardwareValid,
            bool timeValid,
            string serialNo,
            IReadOnlyList<HardwareMatchResult> hardwareMatches,
            SerialNoPayload? payload,
            long? startUnix,
            long? endUnix,
            long? lastUnix)
            => new(
                isValid,
                error,
                signatureValid,
                hardwareValid,
                timeValid,
                serialNo,
                hardwareMatches,
                payload?.RequiredMatchCount ?? 0,
                startUnix.HasValue ? DateTimeOffset.FromUnixTimeSeconds(startUnix.Value) : null,
                endUnix.HasValue ? DateTimeOffset.FromUnixTimeSeconds(endUnix.Value) : null,
                lastUnix.HasValue ? DateTimeOffset.FromUnixTimeSeconds(lastUnix.Value) : null);

        private static bool TryParseLicense(
            string license,
            out LicenseParts? parts,
            out string? error)
        {
            parts = null;
            error = null;

            byte[] lic;
            try
            {
                lic = Convert.FromBase64String(license);
            }
            catch (FormatException)
            {
                error = "授权码不是有效的 Base64 字符串。";
                return false;
            }

            if (lic.Length < 52)
            {
                error = "授权码长度不足。";
                return false;
            }

            var dataCnt = BitConverter.ToInt16(lic, 48);
            if (dataCnt <= 0 || 50 + dataCnt + 2 > lic.Length)
            {
                error = "机器码长度无效。";
                return false;
            }

            var signCnt = BitConverter.ToInt16(lic, 50 + dataCnt);
            if (signCnt <= 0 || 50 + dataCnt + 2 + signCnt > lic.Length)
            {
                error = "签名长度无效。";
                return false;
            }

            var timeOffset = 50 + dataCnt + 2 + signCnt;
            if (timeOffset >= lic.Length)
            {
                error = "缺少授权时间。";
                return false;
            }

            var timeBytes = new byte[lic.Length - timeOffset];
            Buffer.BlockCopy(lic, timeOffset, timeBytes, 0, timeBytes.Length);

            parts = new LicenseParts(
                Convert.ToBase64String(lic, 0, 50 + dataCnt),
                Convert.ToBase64String(lic, 50 + dataCnt + 2, signCnt),
                timeBytes);
            return true;
        }

        private static bool TryDecryptTimes(
            SerialNoParts serialNoParts,
            byte[] timeBytes,
            out long start,
            out long end,
            out long last,
            out string? error)
        {
            start = 0;
            end = 0;
            last = 0;
            error = null;

            try
            {
                var decrypted = EncryptProvider.AESDecrypt(
                    Convert.ToBase64String(timeBytes),
                    serialNoParts.Key,
                    serialNoParts.Iv);
                var values = decrypted.Split('|');
                if (values.Length != 3
                    || !long.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out start)
                    || !long.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out end)
                    || !long.TryParse(values[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out last))
                {
                    error = "授权时间格式错误。";
                    return false;
                }

                return true;
            }
            catch (Exception)
            {
                error = "授权时间解密失败。";
                return false;
            }
        }

        private static string? GetTimeFailure(long now, long start, long end, long last)
        {
            if (end <= start)
            {
                return "授权时间范围无效。";
            }

            if (now < start)
            {
                return "授权尚未开始。";
            }

            if (now >= end)
            {
                return "授权已过期。";
            }

            if (now <= last)
            {
                return "系统时间早于上次验证时间。";
            }

            return null;
        }

        private static bool VerifySign(string str, string sign, string publicKey)
        {
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportFromPem(publicKey);
                return rsa.VerifyData(
                    Encoding.UTF8.GetBytes(str),
                    Convert.FromBase64String(sign),
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private sealed class LicenseParts
        {
            public LicenseParts(string snBase64, string signBase64, byte[] timeBytes)
            {
                SnBase64 = snBase64;
                SignBase64 = signBase64;
                TimeBytes = timeBytes;
            }

            public string SnBase64 { get; }

            public string SignBase64 { get; }

            public byte[] TimeBytes { get; }
        }
    }
}
