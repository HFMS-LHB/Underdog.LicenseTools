using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

/// <summary>
/// 辅助工具页 ViewModel：合并「外部授权校验与反解」（全端）与「本机机器码」（仅 Windows），
/// 与签发表单彻底状态隔离，避免外部验签或本机采集误污染签发单。
/// </summary>
public partial class ToolsViewModel : ViewModelBase
{
    private readonly IFileService _files;
    private readonly IKeyStore _keyStore;
    private readonly LicenseWorkspace _workspace;
    private List<KeyRecord> _savedKeys = new();

    public ToolsViewModel(
        IFileService files,
        IKeyStore keyStore,
        LicenseWorkspace workspace,
        MachineCodeViewModel machineCode)
    {
        _files = files;
        _keyStore = keyStore;
        _workspace = workspace;
        MachineCode = machineCode;

        ActiveTab = "verify";
        VerifyLicenseText = string.Empty;
        VerifyTargetMachineCode = string.Empty;
        VerifyPublicKeyOverride = string.Empty;
        VerifyReportText = string.Empty;
        VerifySummaryText = string.Empty;
        VerifyKeyOptions = new ObservableCollection<KeyPickerOption>
        {
            new(null, "自动匹配本机密钥库（推荐）")
        };
        SelectedVerifyKeyOption = VerifyKeyOptions[0];
    }

    public MachineCodeViewModel MachineCode { get; }

    public bool ShowMachineCodeTab => OperatingSystem.IsWindows();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVerifyTab))]
    [NotifyPropertyChangedFor(nameof(IsMachineTab))]
    public partial string ActiveTab { get; set; }

    public bool IsVerifyTab => ActiveTab == "verify";

    public bool IsMachineTab => ShowMachineCodeTab && ActiveTab == "machine";

    public ObservableCollection<KeyPickerOption> VerifyKeyOptions { get; }

    [ObservableProperty]
    public partial KeyPickerOption? SelectedVerifyKeyOption { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVerifyLicenseText))]
    public partial string VerifyLicenseText { get; set; }

    public bool HasVerifyLicenseText => !string.IsNullOrWhiteSpace(VerifyLicenseText);

    [ObservableProperty]
    public partial string VerifyTargetMachineCode { get; set; }

    [ObservableProperty]
    public partial string VerifyPublicKeyOverride { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVerifyReport))]
    public partial string VerifyReportText { get; set; }

    public bool HasVerifyReport => !string.IsNullOrWhiteSpace(VerifyReportText);

    [ObservableProperty]
    public partial bool VerifyPassed { get; set; }

    [ObservableProperty]
    public partial string VerifySummaryText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdvancedPublicKeyToggleText))]
    public partial bool IsAdvancedPublicKeyExpanded { get; set; }

    public string AdvancedPublicKeyToggleText => IsAdvancedPublicKeyExpanded ? "收起手动公钥 ▲" : "手动粘贴公钥 ▼";

    public async Task InitializeAsync()
    {
        try
        {
            _savedKeys = (await _keyStore.LoadAsync()).ToList();
            var prevKeyId = SelectedVerifyKeyOption?.KeyId;

            VerifyKeyOptions.Clear();
            VerifyKeyOptions.Add(new KeyPickerOption(null, "自动匹配本机密钥库（推荐）"));
            foreach (var k in _savedKeys.Where(k => !string.IsNullOrWhiteSpace(k.PublicKey)))
            {
                VerifyKeyOptions.Add(new KeyPickerOption(k.Id, k.Name));
            }

            SelectedVerifyKeyOption = VerifyKeyOptions.FirstOrDefault(o => o.KeyId == prevKeyId) ?? VerifyKeyOptions[0];

            if (IsMachineTab)
            {
                await MachineCode.InitializeAsync();
            }
        }
        catch (Exception ex)
        {
            SetStatus("加载密钥库失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task SwitchTabAsync(string? tab)
    {
        if (tab == "machine" && ShowMachineCodeTab)
        {
            ActiveTab = "machine";
            await MachineCode.InitializeAsync();
        }
        else if (tab == "verify")
        {
            ActiveTab = "verify";
        }
    }

    [RelayCommand]
    private void ToggleAdvancedPublicKey() => IsAdvancedPublicKeyExpanded = !IsAdvancedPublicKeyExpanded;

    [RelayCommand]
    private async Task OpenLicenseFileAsync()
    {
        var text = await _files.PickTextFileAsync("选择授权文件 (.lic)");
        if (text == null)
        {
            return;
        }

        VerifyLicenseText = text.Trim();
        VerifyExternalLicense();
    }

    [RelayCommand]
    private void VerifyExternalLicense()
    {
        var raw = (VerifyLicenseText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            SetStatus("请先粘贴或打开授权码", StatusKind.Warning);
            return;
        }

        string? explicitPublicKey = null;
        if (!string.IsNullOrWhiteSpace(VerifyPublicKeyOverride))
        {
            explicitPublicKey = VerifyPublicKeyOverride.Trim();
        }
        else if (SelectedVerifyKeyOption?.KeyId is Guid keyId)
        {
            explicitPublicKey = _savedKeys.FirstOrDefault(k => k.Id == keyId)?.PublicKey;
        }

        var result = LicenseVerificationService.VerifyDetailed(
            raw,
            explicitPublicKey,
            _savedKeys,
            expectedProduct: null,
            expectedScope: null,
            targetMachineCodesText: VerifyTargetMachineCode);

        if (!string.IsNullOrEmpty(result.Error))
        {
            VerifyPassed = false;
            VerifySummaryText = "校验未通过";
            VerifyReportText = result.Error;
            SetStatus(result.Error, StatusKind.Warning);
            return;
        }

        VerifyPassed = result.AllPassed;
        VerifySummaryText = result.SummaryText;
        VerifyReportText = result.ReportText;
        SetStatus(
            result.AllPassed ? "授权校验通过" : $"校验异常（{result.PassedCount}/{result.TotalCount} 通过）",
            result.AllPassed ? StatusKind.Success : StatusKind.Error);
    }

    [RelayCommand]
    private async Task BringIntoIssuanceAsync()
    {
        var raw = (VerifyLicenseText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            SetStatus("请先粘贴或打开授权码", StatusKind.Warning);
            return;
        }

        var parsed = LicenseVerificationService.ReverseParse(raw, null, _savedKeys);
        if (!parsed.Success)
        {
            SetStatus(parsed.Error ?? "授权码格式无效，无法带入", StatusKind.Error);
            return;
        }

        if (!await _files.ConfirmAsync(
                "带入签发页",
                "确认用此授权的配置覆盖当前签发表单？",
                "确认带入",
                "取消"))
        {
            return;
        }

        _workspace.PendingReverseFillLicenseToken = raw;
        await AppShell.NavigateToSectionAsync("license");
    }

    [RelayCommand]
    private async Task CopyVerifyReportAsync()
    {
        if (string.IsNullOrWhiteSpace(VerifyReportText))
        {
            return;
        }

        await _files.CopyTextAsync(VerifyReportText);
        SetStatus("已复制校验报告", StatusKind.Success);
    }

    [RelayCommand]
    private void ClearVerify()
    {
        VerifyLicenseText = string.Empty;
        VerifyTargetMachineCode = string.Empty;
        VerifyReportText = string.Empty;
        VerifySummaryText = string.Empty;
    }
}
