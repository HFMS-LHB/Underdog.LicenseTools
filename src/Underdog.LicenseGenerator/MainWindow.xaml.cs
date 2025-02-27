using Microsoft.Win32;

using NETCore.Encrypt;

using System.ComponentModel;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;

namespace Underdog.LicenseGenerator
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void GenSerialNoBtn_Click(object sender, RoutedEventArgs e)
        {
            var sn = LicenseClient.LicenseClient.GenSerialNo();
            if (sn == null)
            {
                MessageBox.Show("生成机器序列号失败！", "提示");
                return;
            }
            SerialNoTxb.Text = sn;
        }

        private void OpenSerialNoBtn_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                var filePath = dialog.FileName;
                SerialNoTxb.Text = File.ReadAllText(filePath);
            }
            catch (Exception)
            {
                MessageBox.Show("加载机器序列号失败！", "提示");
                return;
            }
        }

        private void GenSecretKeyBtn_Click(object sender, RoutedEventArgs e)
        {
            var rsaKey = EncryptProvider.RSAToPem(true);
            if (string.IsNullOrEmpty(rsaKey.publicPem) || string.IsNullOrEmpty(rsaKey.privatePem))
            {
                MessageBox.Show("生成密钥失败！", "提示");
                return;
            }

            OpenFolderDialog dialog = new OpenFolderDialog();
            if (dialog.ShowDialog() != true)
            {
                MessageBox.Show("保存密钥失败！", "提示");
                return;
            }

            try
            {
                var publicPath = Path.Combine(dialog.FolderName, "public_key.pem");
                var privatePath = Path.Combine(dialog.FolderName, "private_key_pkcs8.pem");
                File.WriteAllText(publicPath, rsaKey.publicPem, Encoding.UTF8);
                File.WriteAllText(privatePath, rsaKey.privatePem, Encoding.UTF8);
            }
            catch (Exception)
            {
                MessageBox.Show("保存密钥失败！", "提示");
                return;
            }
          
            PublicKeyTxb.Text = rsaKey.publicPem;
            PrivateKeyTxb.Text = rsaKey.privatePem;
        }

        private void OpenPublicBtn_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                var filePath = dialog.FileName;
                PublicKeyTxb.Text = File.ReadAllText(filePath);
            }
            catch (Exception)
            {
                MessageBox.Show("加载公钥失败！", "提示");
                return;
            }
        }

        private void OpenPrivateBtn_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                var filePath = dialog.FileName;
                PrivateKeyTxb.Text = File.ReadAllText(filePath);
            }
            catch (Exception)
            {
                MessageBox.Show("加载私钥失败！", "提示");
                return;
            }
        }

        private void GenerateLicenceBtn_Click(object sender, RoutedEventArgs e)
        {
            //生成授权文件需要：机器序列号+私钥+授权时间 
            if (string.IsNullOrEmpty(SerialNoTxb.Text))
            {
                MessageBox.Show("生成授权文件需要目标机器的序列号！", "提示");
                return;
            }
            if (string.IsNullOrEmpty(PrivateKeyTxb.Text))
            {
                MessageBox.Show("生成授权文件需要使用私钥！", "提示");
                return;
            }
            if (!ValidityStartDateTxb.SelectedDate.HasValue || !ValidityEndDateTxb.SelectedDate.HasValue)
            {
                MessageBox.Show("生成授权文件需要填写时间！", "提示");
                return;
            }


            long start = new DateTimeOffset(ValidityStartDateTxb.SelectedDate!.Value).ToUnixTimeSeconds();
            long end = new DateTimeOffset(ValidityEndDateTxb.SelectedDate!.Value).ToUnixTimeSeconds();
            if (end <= start)
            {
                MessageBox.Show("授权的终止时间必须大于起始时间！", "提示");
                return;
            }

            var lic = LicenseServer.LicenseServer.GenLicense(SerialNoTxb.Text, PrivateKeyTxb.Text, start, end);

            if (string.IsNullOrEmpty(lic))
            {
                MessageBox.Show("生成授权文件失败！", "提示");
                return;
            }

            OpenFolderDialog dialog = new OpenFolderDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                var licensePath = Path.Combine(dialog.FolderName, "license.lic");
                File.WriteAllText(licensePath, lic, Encoding.UTF8);
            }
            catch (Exception)
            {
                MessageBox.Show("保存授权文件失败！", "提示");
                return;
            }

            LicenceCodeTxb.Text = lic;
        }

        private void OpenLicenceBtn_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            var serialNo = string.Empty;
            var licText = string.Empty;
            DateTime? startTime = null;
            DateTime? endTime = null;
            DateTime? lastVerifyTime = null;
            try
            {
                var filePath = dialog.FileName;
                licText = File.ReadAllText(filePath);

                //显示机器码和时间
                var strs = LicenseServer.LicenseServer.GetLicenseDetail(licText);
                if (strs == null || strs.Length < 3)
                {
                    MessageBox.Show("授权文件无效！", "提示");
                }

                serialNo = strs![0];
                //北京为东8区，比UTC快8小时，转换时要加上这8小时
                startTime = new DateTime(1970, 1, 1, 8, 0, 0).AddSeconds(Convert.ToInt64(strs[1]));
                endTime = new DateTime(1970, 1, 1, 8, 0, 0).AddSeconds(Convert.ToInt64(strs[2]));
                lastVerifyTime = new DateTime(1970, 1, 1, 8, 0, 0).AddSeconds(Convert.ToInt64(strs[3]));
            }
            catch (Exception)
            {
                MessageBox.Show("加载授权文件失败！", "提示");
                return;
            }

            SerialNoTxb.Text = serialNo;
            LicenceCodeTxb.Text = licText;
            ValidityStartDateTxb.SelectedDate = startTime;
            ValidityEndDateTxb.SelectedDate = endTime;
            LastVerifyDateTxb.SelectedDate = lastVerifyTime;
        }

        private void TestLicenceBtn_Click(object sender, RoutedEventArgs e)
        {
            //授权测试需要 机器序列号+公钥
            if (string.IsNullOrEmpty(SerialNoTxb.Text))
            {
                MessageBox.Show("授权测试需要目标机器的序列号！", "提示");
                return;
            }
            if (string.IsNullOrEmpty(PublicKeyTxb.Text))
            {
                MessageBox.Show("授权测试需要使用公钥！", "提示");
                return;
            }

            //无论授权是否通过，都更新校验时间
            if (LicenseClient.LicenseClient.VerifyLicense(LicenceCodeTxb.Text, PublicKeyTxb.Text) == false)
            {
                // LicenseClient.LicenseClient.UpdateVerifyTime(LicenceCodeTxb.Text, "");
                MessageBox.Show("授权文件无效！", "提示");
            }
            else
            {
                // LicenseClient.LicenseClient.UpdateVerifyTime(LicenceCodeTxb.Text, "");
                MessageBox.Show("授权文件有效！", "提示");
            }
        }
    }
}