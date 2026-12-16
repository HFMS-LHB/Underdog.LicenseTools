using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class MachineCodePage : ContentPage
{
    private const double DualColumnBreakpoint = 900;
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
            MachineGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(new GridLength(1.1, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
            };
            MachineGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto),
            };
            Grid.SetRow(ConfigPanel, 0);
            Grid.SetColumn(ConfigPanel, 0);
            Grid.SetRow(ResultPanel, 0);
            Grid.SetColumn(ResultPanel, 1);
        }
        else
        {
            MachineGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star),
            };
            MachineGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            };
            Grid.SetRow(ConfigPanel, 0);
            Grid.SetColumn(ConfigPanel, 0);
            Grid.SetRow(ResultPanel, 1);
            Grid.SetColumn(ResultPanel, 0);
        }
    }
}
