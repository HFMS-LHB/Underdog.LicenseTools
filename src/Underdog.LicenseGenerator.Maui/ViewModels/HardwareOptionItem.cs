using CommunityToolkit.Mvvm.ComponentModel;

using Underdog.LicenseClient;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class HardwareOptionItem : ObservableObject
{
    public HardwareOptionItem(HardwareComponentDescriptor descriptor, bool isSelected)
    {
        Component = descriptor.Component;
        Code = descriptor.Code;
        DisplayName = descriptor.DisplayName;
        Label = $"{descriptor.Code} · {descriptor.DisplayName}";
        IsDefault = descriptor.IsDefault;
        IsSelected = isSelected;
        StatusSummary = "等待读取本机硬件...";
        IsAvailable = true;
    }

    public HardwareComponent Component { get; }

    public string Code { get; }

    public string DisplayName { get; }

    public string Label { get; }

    public bool IsDefault { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsAvailable { get; set; }

    [ObservableProperty]
    public partial string StatusSummary { get; set; }
}
