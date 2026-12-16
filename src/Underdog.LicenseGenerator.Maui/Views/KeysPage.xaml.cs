using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class KeysPage : ContentPage
{
    private const double DualColumnBreakpoint = 880;
    private readonly KeysViewModel _viewModel;
    private bool? _isDualColumn;

    public KeysPage(KeysViewModel viewModel)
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
            KeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(new GridLength(0.85, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1.25, GridUnitType.Star)),
            };
            KeysGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto),
            };
            Grid.SetRow(ListPanel, 0);
            Grid.SetColumn(ListPanel, 0);
            Grid.SetRow(EditorPanel, 0);
            Grid.SetColumn(EditorPanel, 1);
        }
        else
        {
            KeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star),
            };
            KeysGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            };
            Grid.SetRow(ListPanel, 0);
            Grid.SetColumn(ListPanel, 0);
            Grid.SetRow(EditorPanel, 1);
            Grid.SetColumn(EditorPanel, 0);
        }
    }
}
