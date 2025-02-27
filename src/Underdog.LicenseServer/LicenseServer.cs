using NETCore.Encrypt;

using System.Text;

namespace Underdog.LicenseServer
{
    public class LicenseServer
    {
        /// <summary>
        /// 根据机器序列号生成授权License 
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
                var privaterRsa = EncryptProvider.RSAFromPem(privateKey);
                var rsa = EncryptProvider.CreateRsaKey(privaterRsa);
                var sign = EncryptProvider.RSASign(serialNo, rsa.PrivateKey);
                var signBytes = Convert.FromBase64String(sign);
                byte[] signCnt = BitConverter.GetBytes(Convert.ToInt16(signBytes.Length));

                // 序列号
                byte[] sn = Convert.FromBase64String(serialNo);

                //AES加密授权时间
                byte[] aesKey = sn.Skip(0).Take(32).ToArray();
                byte[] aesIV = sn.Skip(32).Take(16).ToArray();
                var key = Encoding.UTF8.GetString(aesKey);
                var iv = Encoding.UTF8.GetString(aesIV);
                var timeStr = EncryptProvider.AESEncrypt(startTime.ToString() + "|" + endTime.ToString() + "|" + startTime.ToString(), key, iv);
                var timeBytes = Convert.FromBase64String(timeStr);

                //序列号 + 签名长度 + 序列号签名 + 授权时间
                byte[] lic = new byte[sn.Length + signCnt.Length + signBytes.Length + timeBytes.Length];
                Buffer.BlockCopy(sn, 0, lic, 0, sn.Length);
                Buffer.BlockCopy(signCnt, 0, lic, sn.Length, signCnt.Length);
                Buffer.BlockCopy(signBytes, 0, lic, sn.Length + signCnt.Length, signBytes.Length);
                Buffer.BlockCopy(timeBytes, 0, lic, sn.Length + signCnt.Length + signBytes.Length, timeBytes.Length);

                //生成License
                string license = string.Empty;
                license = Convert.ToBase64String(lic);
                return license;
            }
            catch (Exception)
            {
                return "";
            }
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
