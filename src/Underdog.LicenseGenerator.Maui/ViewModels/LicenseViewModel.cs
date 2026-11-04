using System.ComponentModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Maui.Services;
using Underdog.LicenseClient;

using Signer = Underdog.LicenseSigning.LicenseSigner;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class LicenseViewModel : ViewModelBase
{
    private const string PrivateKeyFileName = "private_key_pkcs8.pem";
    private const string PublicKeyFileName = "public_key.pem";
    private const string LicenseFileName = "license.lic";

    private readonly IFileService _files;
    private bool _initialized;

    public LicenseViewModel(IFileService files, LicenseWorkspace workspace)
    {
        _files = files;
        Workspace = workspace;
        Workspace.PropertyChanged += OnWorkspacePropertyChanged;
        MachineCodeSummary = "尚未加载机器码。";
        LastVerifyText = "未记录";
    }

    public LicenseWorkspace Workspace { get; }

    [ObservableProperty]
    public partial string MachineCodeSummary { get; set; }

    [ObservableProperty]
    public partial string LastVerifyText { get; set; }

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

        var detail = LicenseCore.GetSerialNoDetail(serialNo.Trim());
        MachineCodeSummary = detail == null
            ? "机器码格式无法识别。"
            : $"参与硬件 {detail.Components.Count} 项：{detail.ComponentSummary}";
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            var privateKey = await _files.ReadAppDataTextAsync(PrivateKeyFileName)
                ?? await _files.ReadAppPackageTextAsync(PrivateKeyFileName);

            if (!string.IsNullOrWhiteSpace(privateKey))
            {
                Workspace.PrivateKey = privateKey.Trim();
                await _files.SaveAppDataTextAsync(PrivateKeyFileName, Workspace.PrivateKey);
                SetStatus("已从本机加载私钥。", StatusKind.Info);
            }

            var publicKey = await _files.ReadAppDataTextAsync(PublicKeyFileName)
                ?? await _files.ReadAppPackageTextAsync(PublicKeyFileName);

            if (!string.IsNullOrWhiteSpace(publicKey))
            {
                Workspace.PublicKey = publicKey.Trim();
            }

            UpdateMachineCodeSummary(Workspace.SerialNo);
        }
        catch (Exception ex)
        {
            SetStatus("初始化失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task OpenMachineCodeAsync()
    {
        var text = await _files.PickTextFileAsync("选择机器码文件");
        if (text == null)
        {
            return;
        }

        Workspace.SerialNo = text.Trim();
        SetStatus("机器码已加载。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task OpenPrivateKeyAsync()
    {
        var text = await _files.PickTextFileAsync("选择私钥 PEM 文件");
        if (text == null)
        {
            return;
        }

        Workspace.PrivateKey = text.Trim();
        await _files.SaveAppDataTextAsync(PrivateKeyFileName, Workspace.PrivateKey);
        SetStatus("私钥已加载并保存到本机。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task OpenPublicKeyAsync()
    {
        var text = await _files.PickTextFileAsync("选择公钥 PEM 文件");
        if (text == null)
        {
            return;
        }

        Workspace.PublicKey = text.Trim();
        await _files.SaveAppDataTextAsync(PublicKeyFileName, Workspace.PublicKey);
        SetStatus("公钥已加载。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task GenerateLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.SerialNo))
        {
            SetStatus("请先加载目标机器码。", StatusKind.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(Workspace.PrivateKey))
        {
            SetStatus("请先加载私钥。", StatusKind.Warning);
            return;
        }

        if (Workspace.EndDate <= Workspace.StartDate)
        {
            SetStatus("授权终止时间必须大于起始时间。", StatusKind.Warning);
            return;
        }

        try
        {
            IsBusy = true;
            var start = new DateTimeOffset(Workspace.StartDate).ToUnixTimeSeconds();
            var end = new DateTimeOffset(Workspace.EndDate).ToUnixTimeSeconds();

            var license = await Task.Run(
                () => Signer.GenLicense(Workspace.SerialNo.Trim(), Workspace.PrivateKey, start, end));

            if (string.IsNullOrEmpty(license))
            {
                SetStatus("生成授权文件失败，请检查私钥和机器码。", StatusKind.Error);
                return;
            }

            Workspace.LicenseCode = license;
            Workspace.LastVerifyDate = Workspace.StartDate;
            LastVerifyText = Workspace.StartDate.ToString("yyyy-MM-dd");
            await _files.SaveAppDataTextAsync(LicenseFileName, license);
            SetStatus("授权文件已生成，可点击“分享授权文件”。", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("生成授权文件失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ShareLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
        {
            SetStatus("请先生成或打开授权文件。", StatusKind.Warning);
            return;
        }

        try
        {
            await _files.ShareTextFileAsync(LicenseFileName, Workspace.LicenseCode, "分享授权文件");
            SetStatus("已打开分享面板。", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("分享失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task OpenLicenseAsync()
    {
        var text = await _files.PickTextFileAsync("选择授权文件");
        if (text == null)
        {
            return;
        }

        try
        {
            var license = text.Trim();
            var details = Signer.GetLicenseDetail(license);
            if (details == null || details.Length < 4)
            {
                SetStatus("授权文件无效。", StatusKind.Error);
                return;
            }

            Workspace.LicenseCode = license;
            Workspace.SerialNo = details[0];
            Workspace.StartDate = FromUnix(details[1]).Date;
            Workspace.EndDate = FromUnix(details[2]).Date;

            var last = FromUnix(details[3]);
            Workspace.LastVerifyDate = last;
            LastVerifyText = last.ToString("yyyy-MM-dd");
            SetStatus("授权文件已加载。", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("加载授权文件失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task TestLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
        {
            SetStatus("请先加载或生成授权文件。", StatusKind.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(Workspace.PublicKey))
        {
            SetStatus("测试授权需要先加载公钥。", StatusKind.Warning);
            return;
        }

        var result = LicenseCore.VerifySignatureAndTime(Workspace.LicenseCode.Trim(), Workspace.PublicKey);
        SetStatus(
            result.IsValid ? "签名和时间校验通过。" : "校验失败：" + result.Error,
            result.IsValid ? StatusKind.Success : StatusKind.Error);

        await _files.ShowAlertAsync("授权文件检查", result.ToDisplayString());
    }

    [RelayCommand]
    private async Task CopyLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
        {
            SetStatus("没有可复制的授权码。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(Workspace.LicenseCode);
        SetStatus("授权码已复制。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task CopySerialNoAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.SerialNo))
        {
            SetStatus("没有可复制的机器码。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(Workspace.SerialNo);
        SetStatus("机器码已复制。", StatusKind.Success);
    }

    private static DateTime FromUnix(string value)
        => DateTimeOffset.FromUnixTimeSeconds(
            long.Parse(value, CultureInfo.InvariantCulture)).LocalDateTime;
}
