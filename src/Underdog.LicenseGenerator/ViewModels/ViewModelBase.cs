using CommunityToolkit.Mvvm.ComponentModel;

using Wpf.Ui.Controls;

namespace Underdog.LicenseGenerator.ViewModels
{
    /// <summary>
    /// 页面 ViewModel 的公共状态：忙碌标记和 InfoBar 状态。
    /// </summary>
    public abstract partial class ViewModelBase : ObservableObject
    {
        [ObservableProperty]
        private string _statusText = string.Empty;

        [ObservableProperty]
        private InfoBarSeverity _statusSeverity = InfoBarSeverity.Informational;

        [ObservableProperty]
        private bool _isStatusOpen;

        [ObservableProperty]
        private bool _isBusy;

        protected void SetStatus(
            string message,
            InfoBarSeverity severity = InfoBarSeverity.Informational)
        {
            StatusText = message;
            StatusSeverity = severity;
            IsStatusOpen = !string.IsNullOrEmpty(message);
        }

        protected void ClearStatus()
        {
            StatusText = string.Empty;
            IsStatusOpen = false;
        }
    }
}
