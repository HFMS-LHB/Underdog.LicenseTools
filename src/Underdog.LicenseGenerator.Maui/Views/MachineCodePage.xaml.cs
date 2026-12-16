using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class MachineCodePage : ContentPage
{
    private const double DualColumnBreakpoint = 860;
    private readonly MachineCodeViewModel _viewModel;
    private bool? _isDualColumn;

    public MachineCodePage(MachineCodeViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
        SizeChanged += OnPageSizeChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        ApplyResponsiveLayout(Width);
        await _viewModel.InitializeAsync();
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        ApplyResponsiveLayout(Width);
    }

    private void ApplyResponsiveLayout(double width)
    {
        if (width <= 0)
        {
            return;
        }

        var useDual = width >= DualColumnBreakpoint;
        if (_isDualColumn == useDual)
        {
            return;
        }

        _isDualColumn = useDual;
        if (useDual)
        {
            if (ConfigColumn.Children.Contains(ResultColumn))
            {
                ConfigColumn.Children.Remove(ResultColumn);
            }

            ConfigColumn.Padding = new Thickness(20, 16, 12, 24);
            ResultColumn.Padding = new Thickness(8, 16, 20, 24);
            ResultScrollView.Content = ResultColumn;
            ResultScrollView.IsVisible = true;
            MachineGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(new GridLength(1.08, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
            };
            Grid.SetColumn(ConfigScrollView, 0);
            Grid.SetColumn(ResultScrollView, 1);
        }
        else
        {
            ResultScrollView.IsVisible = false;
            if (ResultScrollView.Content == ResultColumn)
            {
                ResultScrollView.Content = null;
            }

            ResultColumn.Padding = new Thickness(0);
            ConfigColumn.Padding = new Thickness(16, 14, 16, 24);
            if (!ConfigColumn.Children.Contains(ResultColumn))
            {
                ConfigColumn.Children.Add(ResultColumn);
            }

            MachineGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star),
            };
            Grid.SetColumn(ConfigScrollView, 0);
        }
    }
}
