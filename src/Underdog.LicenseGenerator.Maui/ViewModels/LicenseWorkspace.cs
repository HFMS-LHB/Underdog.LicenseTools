using CommunityToolkit.Mvvm.ComponentModel;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class LicenseWorkspace : ObservableObject
{
    public LicenseWorkspace()
    {
        SerialNo = string.Empty;
        PublicKey = string.Empty;
        PrivateKey = string.Empty;
        LicenseCode = string.Empty;
        StartDate = DateTime.Today;
        EndDate = DateTime.Today.AddYears(1);
    }

    [ObservableProperty]
    public partial string SerialNo { get; set; }

    [ObservableProperty]
    public partial string PublicKey { get; set; }

    [ObservableProperty]
    public partial string PrivateKey { get; set; }

    [ObservableProperty]
    public partial string LicenseCode { get; set; }

    [ObservableProperty]
    public partial DateTime StartDate { get; set; }

    [ObservableProperty]
    public partial DateTime EndDate { get; set; }

    [ObservableProperty]
    public partial DateTime LastVerifyDate { get; set; }
}
