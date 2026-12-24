using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class LicensePage : ContentPage
{
    private const double DesktopDualColumnBreakpoint = 880;

    private readonly LicenseViewModel _viewModel;
    private bool? _isDualColumn;

    public LicensePage(LicenseViewModel viewModel)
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
        await _viewModel.SyncWorkspaceOnAppearingAsync();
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

        var useDual = width >= DesktopDualColumnBreakpoint;
        if (_isDualColumn != useDual)
        {
            _isDualColumn = useDual;
            if (useDual)
            {
                if (LeftColumn.Children.Contains(RightColumn))
                {
                    LeftColumn.Children.Remove(RightColumn);
                }

                RightColumn.Padding = new Thickness(12, 16, 20, 24);
                LeftColumn.Padding = new Thickness(20, 16, 16, 24);
                RightScrollView.Content = RightColumn;
                RightScrollView.IsVisible = true;
                WorkspaceGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(new GridLength(1.42, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                };
                Grid.SetColumn(LeftScrollView, 0);
                Grid.SetColumn(RightScrollView, 1);
            }
            else
            {
                RightScrollView.IsVisible = false;
                if (RightScrollView.Content == RightColumn)
                {
                    RightScrollView.Content = null;
                }

                RightColumn.Padding = new Thickness(0, 0, 0, 0);
                LeftColumn.Padding = new Thickness(16, 14, 16, 24);
                if (!LeftColumn.Children.Contains(RightColumn))
                {
                    LeftColumn.Children.Add(RightColumn);
                }

                WorkspaceGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                };
                Grid.SetColumn(LeftScrollView, 0);
            }
        }
    }
}
