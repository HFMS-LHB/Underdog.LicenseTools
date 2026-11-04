using CommunityToolkit.Mvvm.ComponentModel;

using Microsoft.Maui.Graphics;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public enum StatusKind
{
    Info,
    Success,
    Warning,
    Error,
}

public abstract partial class ViewModelBase : ObservableObject
{
    protected ViewModelBase()
    {
        StatusMessage = string.Empty;
        StatusColor = Colors.Gray;
    }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; }

    [ObservableProperty]
    public partial Color StatusColor { get; set; }

    protected void SetStatus(string message, StatusKind kind = StatusKind.Info)
    {
        StatusMessage = message;
        StatusColor = kind switch
        {
            StatusKind.Success => Colors.Green,
            StatusKind.Warning => Colors.Orange,
            StatusKind.Error => Colors.Red,
            _ => Colors.Gray,
        };
    }
}
