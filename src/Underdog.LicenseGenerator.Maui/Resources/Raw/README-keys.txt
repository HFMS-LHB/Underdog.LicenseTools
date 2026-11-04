把私钥/公钥放到手机上的两种方式
=================================

方式 A：构建时随 APK 打包（适合先跑通，注意 APK 泄露即私钥泄露）
1. 把 private_key_pkcs8.pem 放到本目录（Resources/Raw）。
2. 把 public_key.pem 放到本目录（可选，用于“测试授权”）。
3. 重新构建 APK。
4. App 首次启动会自动读取并复制到应用数据目录。

方式 B：在手机上打开一次（推荐先这样临时使用）
1. 把 private_key_pkcs8.pem 拷贝到手机的“下载”目录。
2. 打开 App → 授权文件 → 打开私钥，选择该文件。
3. App 会把私钥保存到应用数据目录，下次启动自动加载。

安全提示
--------
当前是临时方案：私钥以明文保存在 App 私有数据目录，
并且可以随 APK 打包。后续应改为：
- 密码加密的 PKCS#8 私钥；
- Android Keystore / SecureStorage；
- 指纹或设备锁验证；
- 禁止云备份（AndroidManifest 已设置 allowBackup=false）。
