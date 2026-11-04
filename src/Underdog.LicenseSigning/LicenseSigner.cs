using NETCore.Encrypt;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Underdog.LicenseSigning
{
    /// <summary>
    /// 厂商侧签名能力：生成 RSA 密钥对、签发授权文件、解析授权文件。
    /// 不要分发给客户；客户侧只应引用 Underdog.LicenseClient / Underdog.LicenseCore。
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
        /// 根据机器码生成授权文件。
        /// </summary>
        /// <param name="serialNo"></param>
        /// <param name="privateKey"></param>
        /// <param name="startTime"></param>
        /// <param name="endTime"></param>
        /// <returns></returns>
        public static string GenLicense(string serialNo, string privateKey, long startTime, long endTime)
        {
            try
            {
                return GenLicenseCore(serialNo, privateKey, startTime, endTime);
            }
            catch (Exception)
            {
                return "";
            }
        }

        internal static string GenLicenseCore(string serialNo, string privateKey, long startTime, long endTime)
        {
            // 使用标准 .NET RSA 签名：SHA-256 + PKCS#1 v1.5。
            // 与 NETCore.Encrypt.RSASign 的输出完全一致，已签发的旧授权仍可验证。
            using var rsa = RSA.Create();
            rsa.ImportFromPem(privateKey);
            var signBytes = rsa.SignData(
                Encoding.UTF8.GetBytes(serialNo),
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            byte[] signCnt = BitConverter.GetBytes(Convert.ToInt16(signBytes.Length));

            // 序列号
            byte[] sn = Convert.FromBase64String(serialNo);

            //AES加密授权时间
            byte[] aesKey = sn.Skip(0).Take(32).ToArray();
            byte[] aesIV = sn.Skip(32).Take(16).ToArray();
            var key = Encoding.UTF8.GetString(aesKey);
            var iv = Encoding.UTF8.GetString(aesIV);
            var timeStr = EncryptProvider.AESEncrypt(
                startTime.ToString(CultureInfo.InvariantCulture)
                + "|"
                + endTime.ToString(CultureInfo.InvariantCulture)
                + "|"
                + startTime.ToString(CultureInfo.InvariantCulture),
                key,
                iv);
            var timeBytes = Convert.FromBase64String(timeStr);

            //序列号 + 签名长度 + 序列号签名 + 授权时间
            byte[] lic = new byte[sn.Length + signCnt.Length + signBytes.Length + timeBytes.Length];
            Buffer.BlockCopy(sn, 0, lic, 0, sn.Length);
            Buffer.BlockCopy(signCnt, 0, lic, sn.Length, signCnt.Length);
            Buffer.BlockCopy(signBytes, 0, lic, sn.Length + signCnt.Length, signBytes.Length);
            Buffer.BlockCopy(timeBytes, 0, lic, sn.Length + signCnt.Length + signBytes.Length, timeBytes.Length);

            //生成License
            return Convert.ToBase64String(lic);
        }

        /// <summary>
        /// 获取license的详细信息，包括机器序列号和授权时间
        /// </summary>
        /// <param name="license"></param>
        /// <returns></returns>
        public static string[]? GetLicenseDetail(string license) 
        {
            try
            {
                byte[] lic = Convert.FromBase64String(license);
                //获取加密数据长度
                int dataCnt = BitConverter.ToInt16(lic, 48);
                int signCnt = BitConverter.ToInt16(lic, 50 + dataCnt);
                //获取机器码
                byte[] sn = lic.Skip(0).Take(50 + dataCnt).ToArray();
                //获取时间
                byte[] aesKey = sn.Skip(0).Take(32).ToArray();
                byte[] aesIV = sn.Skip(32).Take(16).ToArray();
                byte[] times = lic.Skip(48 + 2 + dataCnt + 2 + signCnt).ToArray();

                var timesStr = Convert.ToBase64String(times);
                var key = Encoding.UTF8.GetString(aesKey);
                var iv = Encoding.UTF8.GetString(aesIV);
                var decryptTimeStrs = EncryptProvider.AESDecrypt(timesStr, key, iv).Split('|');

                return
                [
                    Convert.ToBase64String(sn),
                decryptTimeStrs[0],
                decryptTimeStrs[1],
                decryptTimeStrs[2],
            ];
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
