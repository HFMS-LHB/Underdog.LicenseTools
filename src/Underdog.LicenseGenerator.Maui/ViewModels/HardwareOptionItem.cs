using CommunityToolkit.Mvvm.ComponentModel;

using Underdog.LicenseClient;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class HardwareOptionItem : ObservableObject
{
    public HardwareOptionItem(HardwareComponentDescriptor descriptor, bool isSelected)
    {
        Component = descriptor.Component;
        Label = $"{descriptor.Code} - {descriptor.DisplayName}";
        IsDefault = descriptor.IsDefault;
        IsSelected = isSelected;
    }

    public HardwareComponent Component { get; }

    public string Label { get; }

    public bool IsDefault { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
