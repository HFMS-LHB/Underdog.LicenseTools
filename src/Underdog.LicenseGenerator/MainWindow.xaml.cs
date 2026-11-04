using Microsoft.Win32;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using Underdog.LicenseClient;

using Client = Underdog.LicenseClient.LicenseClient;
using Server = Underdog.LicenseServer.LicenseServer;

namespace Underdog.LicenseGenerator
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly Dictionary<HardwareComponent, CheckBox> _hardwareCheckBoxes = new();

        public MainWindow()
        {
            InitializeComponent();
            BuildHardwareOptionCheckBoxes();
            BuildMatchRequirementOptions();
        }

        private void BuildHardwareOptionCheckBoxes()
        {
            foreach (var descriptor in HardwareComponentCatalog.All)
            {
                var checkBox = new CheckBox
                {
                    Content = $"{descriptor.DisplayName} ({descriptor.Code})",
                    ToolTip = $"{descriptor.Description}{Environment.NewLine}稳定性：{descriptor.StabilityText}",
                    IsChecked = descriptor.IsDefault,
                    Margin = new Thickness(0, 2, 18, 2),
                };

                HardwareOptionsPanel.Children.Add(checkBox);
                _hardwareCheckBoxes[descriptor.Component] = checkBox;
            }
        }

        private void BuildMatchRequirementOptions()
        {
            MatchRequirementCbx.Items.Add(new ComboBoxItem { Content = "全部一致（推荐）", Tag = 0 });
            MatchRequirementCbx.Items.Add(new ComboBoxItem { Content = "至少 2 项", Tag = 2 });
            MatchRequirementCbx.Items.Add(new ComboBoxItem { Content = "至少 1 项", Tag = 1 });
            MatchRequirementCbx.SelectedIndex = 0;
        }

        private HardwareComponent GetSelectedComponents()
        {
            var components = HardwareComponent.None;
            foreach (var pair in _hardwareCheckBoxes)
            {
                if (pair.Value.IsChecked == true)
                {
                    components |= pair.Key;
                }
            }

            return components;
        }

        private int GetSelectedRequiredMatchCount()
            => MatchRequirementCbx.SelectedItem is ComboBoxItem { Tag: int value } ? value : 0;

        private HardwareOptions? CreateHardwareOptions()
        {
            var components = GetSelectedComponents();
            if (components == HardwareComponent.None)
            {
                MessageBox.Show("请至少勾选一项参与机器码的硬件。", "提示");
                return null;
            }

            return new HardwareOptions
            {
                Components = components,
                RequiredMatchCount = GetSelectedRequiredMatchCount(),
            };
        }

        private async void GenSerialNoBtn_Click(object sender, RoutedEventArgs e)
        {
            var options = CreateHardwareOptions();
            if (options == null)
            {
                return;
            }

            GenSerialNoBtn.IsEnabled = false;
            try
            {
                var sn = await Task.Run(() => Client.GenSerialNo(options));
                if (string.IsNullOrEmpty(sn))
                {
                    MessageBox.Show("生成机器码失败：没有采集到有效硬件，或当前系统不支持。", "提示");
                    return;
                }

                SerialNoTxb.Text = sn;
                var detail = Client.GetSerialNoDetail(sn);
                HardwareInfoTxb.Text = detail?.ToDisplayString() ?? "机器码解析失败。";
                HardwareStatusTxb.Text = detail == null
                    ? string.Empty
                    : $"已生成，参与硬件 {detail.Components.Count} 项。";
            }
            catch (Exception ex)
            {
                MessageBox.Show("生成机器码失败：" + ex.Message, "提示");
            }
            finally
            {
                GenSerialNoBtn.IsEnabled = true;
            }
        }

        private void OpenSerialNoBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                var serialNo = File.ReadAllText(dialog.FileName).Trim();
                SerialNoTxb.Text = serialNo;

                var detail = Client.GetSerialNoDetail(serialNo);
                HardwareInfoTxb.Text = detail?.ToDisplayString() ?? "无法解析机器码。";
                HardwareStatusTxb.Text = detail == null
                    ? "机器码格式无法识别。"
                    : $"已加载机器码，格式 v{detail.FormatVersion}。";
            }
            catch (Exception)
            {
                MessageBox.Show("加载机器序列号失败！", "提示");
            }
        }

        private void GenSecretKeyBtn_Click(object sender, RoutedEventArgs e)
        {
            var rsaKey = Server.GenerateKeyPair();
            if (string.IsNullOrEmpty(rsaKey.publicPem) || string.IsNullOrEmpty(rsaKey.privatePem))
            {
                MessageBox.Show("生成密钥失败！", "提示");
                return;
            }

            var dialog = new OpenFolderDialog();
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
            var dialog = new OpenFileDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                PublicKeyTxb.Text = File.ReadAllText(dialog.FileName);
            }
            catch (Exception)
            {
                MessageBox.Show("加载公钥失败！", "提示");
            }
        }

        private void OpenPrivateBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                PrivateKeyTxb.Text = File.ReadAllText(dialog.FileName);
            }
            catch (Exception)
            {
                MessageBox.Show("加载私钥失败！", "提示");
            }
        }

        private void GenerateLicenceBtn_Click(object sender, RoutedEventArgs e)
        {
            // 生成授权文件需要：机器序列号 + 私钥 + 授权时间
            var serialNo = SerialNoTxb.Text.Trim();
            if (string.IsNullOrEmpty(serialNo))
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

            var start = new DateTimeOffset(ValidityStartDateTxb.SelectedDate!.Value).ToUnixTimeSeconds();
            var end = new DateTimeOffset(ValidityEndDateTxb.SelectedDate!.Value).ToUnixTimeSeconds();
            if (end <= start)
            {
                MessageBox.Show("授权的终止时间必须大于起始时间！", "提示");
                return;
            }

            var lic = Server.GenLicense(serialNo, PrivateKeyTxb.Text, start, end);
            if (string.IsNullOrEmpty(lic))
            {
                MessageBox.Show("生成授权文件失败！", "提示");
                return;
            }

            var dialog = new OpenFolderDialog();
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
            var dialog = new OpenFileDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                var licText = File.ReadAllText(dialog.FileName).Trim();
                var strs = Server.GetLicenseDetail(licText);
                if (strs == null || strs.Length < 4)
                {
                    MessageBox.Show("授权文件无效！", "提示");
                    return;
                }

                var serialNo = strs[0];
                var startTime = DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(strs[1])).LocalDateTime;
                var endTime = DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(strs[2])).LocalDateTime;
                var lastVerifyTime = DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(strs[3])).LocalDateTime;

                SerialNoTxb.Text = serialNo;
                LicenceCodeTxb.Text = licText;
                ValidityStartDateTxb.SelectedDate = startTime;
                ValidityEndDateTxb.SelectedDate = endTime;
                LastVerifyDateTxb.SelectedDate = lastVerifyTime;

                var detail = Client.GetSerialNoDetail(serialNo);
                HardwareInfoTxb.Text = detail?.ToDisplayString() ?? "无法解析授权文件中的机器码。";
                HardwareStatusTxb.Text = detail == null
                    ? string.Empty
                    : $"授权文件中的机器码：v{detail.FormatVersion}，{detail.Components.Count} 项硬件。";
            }
            catch (Exception)
            {
                MessageBox.Show("加载授权文件失败！", "提示");
            }
        }

        private void TestLicenceBtn_Click(object sender, RoutedEventArgs e)
        {
            // 授权测试需要：授权码 + 公钥（机器码已经包含在授权码里）
            var license = LicenceCodeTxb.Text.Trim();
            if (string.IsNullOrEmpty(license))
            {
                MessageBox.Show("授权测试需要授权码！", "提示");
                return;
            }

            if (string.IsNullOrEmpty(PublicKeyTxb.Text))
            {
                MessageBox.Show("授权测试需要使用公钥！", "提示");
                return;
            }

            var result = Client.VerifyLicenseDetail(license, PublicKeyTxb.Text);
            MessageBox.Show(
                result.ToDisplayString(),
                result.IsValid ? "授权文件有效" : "授权文件无效");
        }

        private async void RefreshHardwareBtn_Click(object sender, RoutedEventArgs e)
        {
            RefreshHardwareBtn.IsEnabled = false;
            HardwareStatusTxb.Text = "正在读取...";
            try
            {
                var all = await Task.Run(
                    () => Client.GetMachineInfo(new HardwareOptions { Components = HardwareComponent.All }));

                if (all.Count == 0 || all.All(v => !v.IsAvailable))
                {
                    HardwareInfoTxb.Text = "没有采集到硬件信息。";
                    HardwareStatusTxb.Text = "读取失败。";
                    return;
                }

                HardwareInfoTxb.Text = FormatHardwareInfo(all);
                HardwareStatusTxb.Text = $"已读取 {all.Count(v => v.IsAvailable)}/{all.Count} 项。";
            }
            catch (Exception ex)
            {
                MessageBox.Show("读取硬件信息失败：" + ex.Message, "提示");
                HardwareStatusTxb.Text = string.Empty;
            }
            finally
            {
                RefreshHardwareBtn.IsEnabled = true;
            }
        }

        private string FormatHardwareInfo(IReadOnlyList<HardwareComponentValue> values)
        {
            var lines = new List<string>
            {
                "* = 已勾选参与机器码",
                "编码  名称                 当前值",
                "------------------------------------------------------------",
            };

            foreach (var item in values)
            {
                var selected = _hardwareCheckBoxes.TryGetValue(item.Component, out var checkBox)
                    && checkBox.IsChecked == true;
                var mark = selected ? "*" : " ";
                var value = item.IsAvailable
                    ? item.Value
                    : $"[未获取] {item.Error}".TrimEnd();
                lines.Add($"{mark} [{item.Code,-4}] {item.DisplayName,-16} = {value}");
            }

            return string.Join(Environment.NewLine, lines);
        }
    }
}
