using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Services;

using Wpf.Ui.Controls;

using Client = Underdog.LicenseClient.LicenseClient;
using Signer = Underdog.LicenseSigning.LicenseSigner;

namespace Underdog.LicenseGenerator.ViewModels
{
    /// <summary>
    /// 授权文件页：机器码导入、密钥管理、授权时间、授权文件生成与校验。
    /// </summary>
    public partial class LicenseViewModel : ViewModelBase
    {
        private readonly IDialogService _dialogs;

        public LicenseViewModel(IDialogService dialogs, LicenseWorkspace workspace)
        {
            _dialogs = dialogs;
            Workspace = workspace;
            Workspace.PropertyChanged += OnWorkspacePropertyChanged;
        }

        public LicenseWorkspace Workspace { get; }

        [ObservableProperty]
        private string _machineCodeSummary = "尚未加载机器码。";

        private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LicenseWorkspace.SerialNo))
            {
                UpdateMachineCodeSummary(Workspace.SerialNo);
            }
        }

        private void UpdateMachineCodeSummary(string serialNo)
        {
            if (string.IsNullOrWhiteSpace(serialNo))
            {
                MachineCodeSummary = "尚未加载机器码。";
                return;
            }

            var detail = Client.GetSerialNoDetail(serialNo.Trim());
            MachineCodeSummary = detail == null
                ? "机器码格式无法识别。"
                : $"参与硬件 {detail.Components.Count} 项：{detail.ComponentSummary}";
        }

        [RelayCommand]
        private void OpenMachineCode()
        {
            var path = _dialogs.OpenFile("打开机器码文件", "机器码文件|*.txt;*.lic|所有文件|*.*");
            if (path == null)
            {
                return;
            }

            try
            {
                var serialNo = File.ReadAllText(path).Trim();
                Workspace.SerialNo = serialNo;
                SetStatus("机器码已加载。", InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                SetStatus("加载机器码失败：" + ex.Message, InfoBarSeverity.Error);
            }
        }

        [RelayCommand]
        private void GenerateKeyPair()
        {
            try
            {
                var keys = Signer.GenerateKeyPair();
                Workspace.PublicKey = keys.publicPem;
                Workspace.PrivateKey = keys.privatePem;

                var folder = _dialogs.PickFolder("选择密钥保存目录");
                if (folder == null)
                {
                    SetStatus("已生成密钥对（未保存到文件）。", InfoBarSeverity.Informational);
                    return;
                }

                File.WriteAllText(
                    Path.Combine(folder, "public_key.pem"),
                    keys.publicPem,
                    Encoding.UTF8);
                File.WriteAllText(
                    Path.Combine(folder, "private_key_pkcs8.pem"),
                    keys.privatePem,
                    Encoding.UTF8);
                SetStatus("已生成密钥对并保存到 " + folder, InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                SetStatus("生成密钥失败：" + ex.Message, InfoBarSeverity.Error);
            }
        }

        [RelayCommand]
        private void OpenPublicKey()
        {
            var path = _dialogs.OpenFile("打开公钥", "PEM 文件|*.pem;*.txt|所有文件|*.*");
            if (path == null)
            {
                return;
            }

            try
            {
                Workspace.PublicKey = File.ReadAllText(path);
                SetStatus("公钥已加载。", InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                SetStatus("加载公钥失败：" + ex.Message, InfoBarSeverity.Error);
            }
        }

        [RelayCommand]
        private void OpenPrivateKey()
        {
            var path = _dialogs.OpenFile("打开私钥", "PEM 文件|*.pem;*.txt|所有文件|*.*");
            if (path == null)
            {
                return;
            }

            try
            {
                Workspace.PrivateKey = File.ReadAllText(path);
                SetStatus("私钥已加载。", InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                SetStatus("加载私钥失败：" + ex.Message, InfoBarSeverity.Error);
            }
        }

        [RelayCommand]
        private void GenerateLicense()
        {
            if (string.IsNullOrWhiteSpace(Workspace.SerialNo))
            {
                SetStatus("生成授权文件需要目标机器的机器码。", InfoBarSeverity.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(Workspace.PrivateKey))
            {
                SetStatus("生成授权文件需要使用私钥。", InfoBarSeverity.Warning);
                return;
            }

            if (!Workspace.StartDate.HasValue || !Workspace.EndDate.HasValue)
            {
                SetStatus("请填写授权起始和终止时间。", InfoBarSeverity.Warning);
                return;
            }

            var start = new DateTimeOffset(Workspace.StartDate.Value).ToUnixTimeSeconds();
            var end = new DateTimeOffset(Workspace.EndDate.Value).ToUnixTimeSeconds();
            if (end <= start)
            {
                SetStatus("授权终止时间必须大于起始时间。", InfoBarSeverity.Warning);
                return;
            }

            var license = Signer.GenLicense(
                Workspace.SerialNo.Trim(),
                Workspace.PrivateKey,
                start,
                end);
            if (string.IsNullOrEmpty(license))
            {
                SetStatus("生成授权文件失败：请检查私钥和机器码。", InfoBarSeverity.Error);
                return;
            }

            Workspace.LicenseCode = license;
            Workspace.LastVerifyDate = Workspace.StartDate;

            var path = _dialogs.SaveFile(
                "保存授权文件",
                "授权文件|*.lic|所有文件|*.*",
                "license.lic");
            if (path == null)
            {
                SetStatus("授权文件已生成（未保存到文件）。", InfoBarSeverity.Success);
                return;
            }

            try
            {
                File.WriteAllText(path, license, Encoding.UTF8);
                SetStatus("授权文件已生成并保存。", InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                SetStatus("保存授权文件失败：" + ex.Message, InfoBarSeverity.Error);
            }
        }

        [RelayCommand]
        private void OpenLicense()
        {
            var path = _dialogs.OpenFile("打开授权文件", "授权文件|*.lic|所有文件|*.*");
            if (path == null)
            {
                return;
            }

            try
            {
                var license = File.ReadAllText(path).Trim();
                var details = Signer.GetLicenseDetail(license);
                if (details == null || details.Length < 4)
                {
                    SetStatus("授权文件无效。", InfoBarSeverity.Error);
                    return;
                }

                Workspace.LicenseCode = license;
                Workspace.SerialNo = details[0];
                Workspace.StartDate = DateTimeOffset
                    .FromUnixTimeSeconds(Convert.ToInt64(details[1], CultureInfo.InvariantCulture))
                    .LocalDateTime;
                Workspace.EndDate = DateTimeOffset
                    .FromUnixTimeSeconds(Convert.ToInt64(details[2], CultureInfo.InvariantCulture))
                    .LocalDateTime;
                Workspace.LastVerifyDate = DateTimeOffset
                    .FromUnixTimeSeconds(Convert.ToInt64(details[3], CultureInfo.InvariantCulture))
                    .LocalDateTime;
                SetStatus("授权文件已加载。", InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                SetStatus("加载授权文件失败：" + ex.Message, InfoBarSeverity.Error);
            }
        }

        [RelayCommand]
        private void TestLicense()
        {
            if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
            {
                SetStatus("请先加载或生成授权码。", InfoBarSeverity.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(Workspace.PublicKey))
            {
                SetStatus("测试授权文件需要使用公钥。", InfoBarSeverity.Warning);
                return;
            }

            var result = Client.VerifyLicenseDetail(Workspace.LicenseCode.Trim(), Workspace.PublicKey);
            SetStatus(
                result.IsValid
                    ? $"授权文件有效，硬件 {result.MatchedCount}/{result.HardwareMatches.Count} 项匹配。"
                    : "授权文件无效：" + result.Error,
                result.IsValid ? InfoBarSeverity.Success : InfoBarSeverity.Error);

            _dialogs.ShowInfo(
                result.ToDisplayString(),
                result.IsValid ? "授权文件有效" : "授权文件无效");
        }

        [RelayCommand]
        private void CopyLicense()
        {
            if (string.IsNullOrEmpty(Workspace.LicenseCode))
            {
                SetStatus("没有可复制的授权码。", InfoBarSeverity.Warning);
                return;
            }

            SetStatus(
                _dialogs.TrySetClipboardText(Workspace.LicenseCode)
                    ? "授权码已复制到剪贴板。"
                    : "复制失败。",
                InfoBarSeverity.Informational);
        }
    }
}
