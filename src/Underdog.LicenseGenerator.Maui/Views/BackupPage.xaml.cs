using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class BackupPage : ContentPage
{
    private const double DualColumnBreakpoint = 880;
    private readonly BackupViewModel _viewModel;
    private bool? _isDualColumn;

    public BackupPage(BackupViewModel viewModel)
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
        await _viewModel.RefreshOnAppearingAsync();
    }

    protected override async void OnDisappearing()
    {
        base.OnDisappearing();
        await _viewModel.FlushPendingSaveAsync();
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
            BackupGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1.1, GridUnitType.Star)),
            };
            BackupGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto),
            };
            Grid.SetRow(ConfigPanel, 0);
            Grid.SetColumn(ConfigPanel, 0);
            Grid.SetRow(ListPanel, 0);
            Grid.SetColumn(ListPanel, 1);
        }
        else
        {
            BackupGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star),
            };
            BackupGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            };
            Grid.SetRow(ConfigPanel, 0);
            Grid.SetColumn(ConfigPanel, 0);
            Grid.SetRow(ListPanel, 1);
            Grid.SetColumn(ListPanel, 0);
        }
    }
}
