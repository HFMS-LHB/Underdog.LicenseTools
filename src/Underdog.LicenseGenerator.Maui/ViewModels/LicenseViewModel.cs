using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Maui.Models;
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
    private readonly IKeyStore _keyStore;
    private bool _initialized;

    public LicenseViewModel(IFileService files, IKeyStore keyStore, LicenseWorkspace workspace)
    {
        _files = files;
        _keyStore = keyStore;
        Workspace = workspace;
        Workspace.PropertyChanged += OnWorkspacePropertyChanged;
        MachineCodeSummary = "尚未加载机器码。";
        LastVerifyText = "未记录";
    }

    public LicenseWorkspace Workspace { get; }

    public ObservableCollection<KeyRecord> KeyRecords { get; } = new();

    [ObservableProperty]
    public partial KeyRecord? SelectedKeyRecord { get; set; }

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

    public async Task RefreshKeyRecordsAsync()
    {
        try
        {
            var selectedId = SelectedKeyRecord?.Id;
            var records = await _keyStore.LoadAsync();

            KeyRecords.Clear();
            foreach (var record in records)
            {
                KeyRecords.Add(record);
            }

            SelectedKeyRecord = selectedId.HasValue
                ? KeyRecords.FirstOrDefault(record => record.Id == selectedId.Value)
                : KeyRecords.FirstOrDefault();
        }
        catch (Exception ex)
        {
            SetStatus("加载密钥记录失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private void ApplyPrivateKey()
        => ApplyKey(includePrivate: true, includePublic: false);

    [RelayCommand]
    private void ApplyPublicKey()
        => ApplyKey(includePrivate: false, includePublic: true);

    [RelayCommand]
    private void ApplyBothKeys()
        => ApplyKey(includePrivate: true, includePublic: true);

    private void ApplyKey(bool includePrivate, bool includePublic)
    {
        var record = SelectedKeyRecord;
        if (record == null)
        {
            SetStatus("请先在“密钥管理”页添加并选择密钥记录。", StatusKind.Warning);
            return;
        }

        var applied = new List<string>();
        var missing = new List<string>();

        if (includePrivate)
        {
            if (!string.IsNullOrWhiteSpace(record.PrivateKey))
            {
                Workspace.PrivateKey = record.PrivateKey.Trim();
                applied.Add("私钥");
            }
            else
            {
                missing.Add("私钥");
            }
        }

        if (includePublic)
        {
            if (!string.IsNullOrWhiteSpace(record.PublicKey))
            {
                Workspace.PublicKey = record.PublicKey.Trim();
                applied.Add("公钥");
            }
            else
            {
                missing.Add("公钥");
            }
        }

        if (applied.Count == 0)
        {
            SetStatus($"所选记录没有{string.Join("或", missing)}。", StatusKind.Warning);
            return;
        }

        var message = $"已从“{record.Name}”应用 {string.Join("、", applied)}。";
        if (missing.Count > 0)
        {
            message += " 缺少：" + string.Join("、", missing) + "。";
        }

        SetStatus(message, missing.Count > 0 ? StatusKind.Warning : StatusKind.Success);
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

    /// <summary>快捷设置授权期限：起始取今天（或用户已选的未来起始），终止 = 起始 + N 个月。</summary>
    [RelayCommand]
    private void SetDuration(string? monthsText)
    {
        if (!int.TryParse(monthsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var months)
            || months <= 0)
        {
            return;
        }

        var today = DateTime.Today;
        var start = Workspace.StartDate.Date >= today ? Workspace.StartDate.Date : today;
        Workspace.StartDate = start;
        Workspace.EndDate = start.AddMonths(months);
        SetStatus($"授权时间已设为 {start:yyyy-MM-dd} 至 {Workspace.EndDate:yyyy-MM-dd}。", StatusKind.Info);
    }

    [RelayCommand]
    private async Task GenerateLicenseAsync()    {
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
