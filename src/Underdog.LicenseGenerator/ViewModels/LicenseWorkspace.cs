using System;

using CommunityToolkit.Mvvm.ComponentModel;

namespace Underdog.LicenseGenerator.ViewModels
{
    /// <summary>
    /// 机器码页和授权页共享的状态。
    /// </summary>
    public partial class LicenseWorkspace : ObservableObject
    {
        [ObservableProperty]
        private string _serialNo = string.Empty;

        [ObservableProperty]
        private string _publicKey = string.Empty;

        [ObservableProperty]
        private string _privateKey = string.Empty;

        [ObservableProperty]
        private string _licenseCode = string.Empty;

        [ObservableProperty]
        private DateTime? _startDate = DateTime.Today;

        [ObservableProperty]
        private DateTime? _endDate = DateTime.Today.AddYears(1);

        [ObservableProperty]
        private DateTime? _lastVerifyDate;
    }
}
