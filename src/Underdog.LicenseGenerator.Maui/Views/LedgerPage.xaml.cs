using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class LedgerPage : ContentPage
{
    private const double DualColumnBreakpoint = 880;
    private readonly LedgerViewModel _viewModel;
    private bool? _isDualColumn;

    public LedgerPage(LedgerViewModel viewModel)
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
            if (ListColumn.Children.Contains(DetailColumn))
            {
                ListColumn.Children.Remove(DetailColumn);
            }

            ListColumn.Padding = new Thickness(20, 14, 12, 24);
            DetailColumn.Padding = new Thickness(8, 14, 20, 24);
            DetailScrollView.Content = DetailColumn;
            DetailScrollView.IsVisible = true;
            LedgerGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(new GridLength(0.95, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1.05, GridUnitType.Star)),
            };
            Grid.SetColumn(ListScrollView, 0);
            Grid.SetColumn(DetailScrollView, 1);
        }
        else
        {
            DetailScrollView.IsVisible = false;
            if (DetailScrollView.Content == DetailColumn)
            {
                DetailScrollView.Content = null;
            }

            DetailColumn.Padding = new Thickness(0);
            ListColumn.Padding = new Thickness(16, 12, 16, 24);
            if (!ListColumn.Children.Contains(DetailColumn))
            {
                ListColumn.Children.Add(DetailColumn);
            }

            LedgerGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star),
            };
            Grid.SetColumn(ListScrollView, 0);
        }
    }
}
