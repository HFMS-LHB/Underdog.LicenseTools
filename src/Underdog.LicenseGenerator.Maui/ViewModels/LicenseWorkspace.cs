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
