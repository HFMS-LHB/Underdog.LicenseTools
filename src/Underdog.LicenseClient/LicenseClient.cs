using NETCore.Encrypt;
using NETCore.Encrypt.Internal;

using System.Text;

namespace Underdog.LicenseClient
{
    public class LicenseClient
    {
        /// <summary>
        /// 根据硬件信息生成机器序列号
        /// </summary>
        /// <returns></returns>
        public static string GenSerialNo()
        {
            try
            {
                return GetHardware();
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static string GetHardware(AESKey? aesKey = null)
        {
            //获取硬件信息
            string info = ComputerHelper.GetComputeInfo();

            AESKey tempAES;
            tempAES = aesKey == null ? EncryptProvider.CreateAesKey() : aesKey;

            var encryptInfo = EncryptProvider.AESEncrypt(info, tempAES.Key, tempAES.IV);
            var encrypted = Convert.FromBase64String(encryptInfo);
            var key = Encoding.UTF8.GetBytes(tempAES.Key);
            var iv = Encoding.UTF8.GetBytes(tempAES.IV);

            byte[] dataCnt = BitConverter.GetBytes(Convert.ToInt16(encrypted.Length));
            byte[] res = new byte[key.Length + iv.Length + dataCnt.Length + encrypted.Length];

            Buffer.BlockCopy(key, 0, res, 0, key.Length);
            Buffer.BlockCopy(iv, 0, res, key.Length, iv.Length);
            //拼接加密数据
            Buffer.BlockCopy(dataCnt, 0, res, key.Length + iv.Length, dataCnt.Length);
            Buffer.BlockCopy(encrypted, 0, res, key.Length + iv.Length + dataCnt.Length, encrypted.Length);

            //生成机器序列号
            info = Convert.ToBase64String(res);

            return info;
        }

        /// <summary>
        /// 校验授权文件
        /// </summary>
        /// <param name="license"></param>
        /// <param name="publicKey"></param>
        /// <returns></returns>
        public static bool VerifyLicense(string license, string publicKey)
        {
            try
            {
                byte[] lic = Convert.FromBase64String(license);

                //获取AES密钥信息
                byte[] aesKey = lic.Skip(0).Take(32).ToArray();
                byte[] aesIV = lic.Skip(32).Take(16).ToArray();

                //获取加密数据长度
                int dataCnt = BitConverter.ToInt16(lic, 48);

                //获取加密数据
                byte[] data = lic.Skip(50).Take(dataCnt).ToArray();

                //获取签名长度
                int signCnt = BitConverter.ToInt16(lic, 50 + data.Length);

                //获取签名
                byte[] sign = lic.Skip(50 + dataCnt + 2).Take(signCnt).ToArray();
                string signStr = Convert.ToBase64String(sign);
                //Console.WriteLine("get sign: " + signStr);

                //获取时间
                byte[] times = lic.Skip(48 + 2 + dataCnt + 2 + signCnt).ToArray();

                var timesStr = Convert.ToBase64String(times);
                var key = Encoding.UTF8.GetString(aesKey);
                var iv = Encoding.UTF8.GetString(aesIV);
                var decryptTimeStrs = EncryptProvider.AESDecrypt(timesStr, key, iv).Split('|');

                //获取签名的对象
                byte[] sn = lic.Skip(0).Take(50 + dataCnt).ToArray();
                string snStr = Convert.ToBase64String(sn);
                //Console.WriteLine("get sn: " + snStr);

                //验签
                if (VerifySign(snStr, signStr, publicKey) == false)
                    return false;

                //校验机器序列号
                

                if (CheckHardware(snStr, aesKey, aesIV) == false)
                    return false;

                //校验授权时间
                if (decryptTimeStrs.Length != 3 || CheckTime(decryptTimeStrs[0], decryptTimeStrs[1], decryptTimeStrs[2]) == false)
                    return false;

                return true;
            }
            catch (Exception)
            {

                return false;
            }

        }

        /// <summary>
        /// 更新验证时间
        /// </summary>
        /// <param name="license"></param>
        /// <param name="path"></param>
        /// <returns></returns>
        public static bool UpdateVerifyTime(string license, string path) 
        {
            try
            {
                byte[] lic = Convert.FromBase64String(license);
                byte[] now = BitConverter.GetBytes(new DateTimeOffset(DateTime.UtcNow).ToUnixTimeSeconds());
                int dataCnt = BitConverter.ToInt16(lic, 48);
                byte[] aesKey = lic.Skip(0).Take(32).ToArray();
                byte[] aesIV = lic.Skip(32).Take(16).ToArray();
                int signCnt = BitConverter.ToInt16(lic, 50 + dataCnt);
                byte[] times = lic.Skip(48 + 2 + dataCnt + 2 + signCnt).ToArray();

                var timesStr = Convert.ToBase64String(times);
                var key = Encoding.UTF8.GetString(aesKey);
                var iv = Encoding.UTF8.GetString(aesIV);
                var decryptTimeStrs = EncryptProvider.AESDecrypt(timesStr, key, iv).Split('|');

                long nowTime = BitConverter.ToInt64(now, 0);
                long lastTime = Convert.ToInt64(decryptTimeStrs[2]);

                //时间只能递增
                if (lastTime >= nowTime)
                    return true;

                decryptTimeStrs[2] = nowTime.ToString();


                var encryptInfo = EncryptProvider.AESEncrypt(string.Join("|", decryptTimeStrs), key, iv);
                // var encrypted = Encoding.UTF8.GetBytes(encryptInfo);
                var encrypted = Convert.FromBase64String(encryptInfo);

                var timeStartPoint = 48 + 2 + dataCnt + 2 + signCnt;
                byte[] newlic = new byte[timeStartPoint + encrypted.Length];
                Buffer.BlockCopy(lic, 0, newlic, 0, timeStartPoint);
                Buffer.BlockCopy(encrypted, 0, newlic, timeStartPoint, encrypted.Length);

                license = Convert.ToBase64String(newlic);

                File.WriteAllText(path, license, Encoding.UTF8);

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool VerifySign(string str, string sign, string publicKey) 
        {
            try
            {
                var publicKeyPemRsa = EncryptProvider.RSAFromPem(publicKey);
                var publicKeyRsa = EncryptProvider.CreateRsaKey(publicKeyPemRsa, false);
                return EncryptProvider.RSAVerify(str, sign, publicKeyRsa.PublicKey);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 检查硬件信息 
        /// </summary>
        /// <param name="sn"></param>
        /// <param name="key"></param>
        /// <param name="iv"></param>
        /// <returns></returns>
        private static bool CheckHardware(string sn, byte[] key, byte[] iv)
        {
            var aesKey = EncryptProvider.CreateAesKey();
            aesKey.Key = Encoding.UTF8.GetString(key);
            aesKey.IV = Encoding.UTF8.GetString(iv);
            return sn == GetHardware(aesKey);
        }

        /// <summary>
        /// 检查授权时间
        /// </summary>
        /// <param name="startTime"></param>
        /// <param name="endTime"></param>
        /// <param name="lastTime"></param>
        /// <returns></returns>
        private static bool CheckTime(string startTime, string endTime, string lastTime)
        {
            long now = new DateTimeOffset(DateTime.UtcNow).ToUnixTimeSeconds();
            long start = Convert.ToInt64(startTime);
            long end = Convert.ToInt64(endTime);
            long last = Convert.ToInt64(lastTime);

            if (end <= start)
                return false;
            if (now < start || now >= end)
                return false;
            if (now <= last)
                return false;

            return true;
        }
    }
}
