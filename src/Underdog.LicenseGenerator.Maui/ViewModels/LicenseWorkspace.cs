using CommunityToolkit.Mvvm.ComponentModel;

using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

/// <summary>由签发台账触发“一键续期”或“同客户签新机”时传递给签发工作台的一次性上下文。</summary>
public sealed record LedgerIssuanceHandoff(
    IReadOnlyList<IssuanceRecord> SourceRecords,
    bool IsRenewalMode);

public partial class LicenseWorkspace : ObservableObject
{
    public LicenseWorkspace()
    {
        SerialNo = string.Empty;
        PublicKey = string.Empty;
        PrivateKey = string.Empty;
        ActiveKeyName = string.Empty;
        LicenseCode = string.Empty;
        StartDate = DateTime.Today;
        EndDate = DateTime.Today.AddYears(1);
        Product = string.Empty;
        Scope = LicenseScopes.Standalone;
        LicenseType = LicenseTypes.Official;
        IsPermanent = false;
        WarnDays = 15;
        Customer = string.Empty;
        ClaimsText = string.Empty;
    }

    [ObservableProperty]
    public partial string SerialNo { get; set; }

    [ObservableProperty]
    public partial string PublicKey { get; set; }

    [ObservableProperty]
    public partial string PrivateKey { get; set; }

    [ObservableProperty]
    public partial Guid? ActiveKeyId { get; set; }

    [ObservableProperty]
    public partial string ActiveKeyName { get; set; }

    [ObservableProperty]
    public partial Guid? ActiveProductProfileId { get; set; }

    [ObservableProperty]
    public partial Guid? ActiveCustomerId { get; set; }

    /// <summary>由“客户与方案”页点击“去签发”时写入的一次性交接目标。</summary>
    public Guid? PendingSelectProductProfileId { get; set; }

    /// <summary>由“客户与方案”页点击“去签发”时写入的一次性交接目标。</summary>
    public Guid? PendingSelectCustomerId { get; set; }

    /// <summary>由“签发台账”页点击“一键续期”或“同客户签新机”时写入的一次性交接目标。</summary>
    public LedgerIssuanceHandoff? PendingLedgerHandoff { get; set; }

    /// <summary>由“辅助工具 → 本机机器码”页点击“用此机器码去签发”时写入的一次性机器码。</summary>
    public string? PendingMachineCodeFromTool { get; set; }

    /// <summary>由“辅助工具 → 外部授权校验”页点击“带入签发页”时写入的一次性授权码文本。</summary>
    public string? PendingReverseFillLicenseToken { get; set; }

    /// <summary>由“客户与方案”页点击“查看台账”时传递给台账页的一次性客户筛选名称。</summary>
    public string? PendingLedgerFilterCustomerName { get; set; }

    /// <summary>用户在“密钥管理”页显式指定了签发密钥时置 true，避免冷启动首次恢复方案静默覆盖。</summary>
    public bool ExplicitKeySelectedByUser { get; set; }

    /// <summary>本地工作区数据版本号：任一页面写库或云端恢复后递增，用于跨页无感同步。</summary>
    public long DataVersion { get; private set; }

    public void NotifyDataChanged() => DataVersion++;

    [ObservableProperty]
    public partial string LicenseCode { get; set; }

    [ObservableProperty]
    public partial DateTime StartDate { get; set; }

    [ObservableProperty]
    public partial DateTime EndDate { get; set; }

    [ObservableProperty]
    public partial string Product { get; set; }

    [ObservableProperty]
    public partial string Scope { get; set; }

    [ObservableProperty]
    public partial string LicenseType { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEndDateEnabled))]
    public partial bool IsPermanent { get; set; }

    public bool IsEndDateEnabled => !IsPermanent;

    [ObservableProperty]
    public partial int WarnDays { get; set; }

    [ObservableProperty]
    public partial string Customer { get; set; }

    [ObservableProperty]
    public partial string ClaimsText { get; set; }
}
