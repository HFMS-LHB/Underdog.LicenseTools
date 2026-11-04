using CommunityToolkit.Mvvm.ComponentModel;

using Underdog.LicenseClient;

namespace Underdog.LicenseGenerator.ViewModels
{
    /// <summary>
    /// 硬件勾选项。
    /// </summary>
    public partial class HardwareOptionItem : ObservableObject
    {
        public HardwareOptionItem(HardwareComponentDescriptor descriptor, bool isSelected)
        {
            Component = descriptor.Component;
            Code = descriptor.Code;
            DisplayName = descriptor.DisplayName;
            Description = descriptor.Description;
            StabilityText = descriptor.StabilityText;
            IsDefault = descriptor.IsDefault;
            _isSelected = isSelected;
        }

        public HardwareComponent Component { get; }

        public string Code { get; }

        public string DisplayName { get; }

        public string Description { get; }

        public string StabilityText { get; }

        public bool IsDefault { get; }

        public string Label => $"{DisplayName} ({Code})";

        public string ToolTip => $"{Description}\n稳定性：{StabilityText}";

        [ObservableProperty]
        private bool _isSelected;
    }
}
