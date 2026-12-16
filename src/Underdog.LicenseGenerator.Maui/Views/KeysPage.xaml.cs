using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class KeysPage : ContentPage
{
    private const double DualColumnBreakpoint = 860;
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
            if (ListColumn.Children.Contains(EditorColumn))
            {
                ListColumn.Children.Remove(EditorColumn);
            }

            ListColumn.Padding = new Thickness(20, 16, 12, 24);
            EditorColumn.Padding = new Thickness(8, 16, 20, 24);
            EditorScrollView.Content = EditorColumn;
            EditorScrollView.IsVisible = true;
            KeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(new GridLength(0.78, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1.22, GridUnitType.Star)),
            };
            Grid.SetColumn(ListScrollView, 0);
            Grid.SetColumn(EditorScrollView, 1);
        }
        else
        {
            EditorScrollView.IsVisible = false;
            if (EditorScrollView.Content == EditorColumn)
            {
                EditorScrollView.Content = null;
            }

            EditorColumn.Padding = new Thickness(0);
            ListColumn.Padding = new Thickness(16, 14, 16, 24);
            if (!ListColumn.Children.Contains(EditorColumn))
            {
                ListColumn.Children.Add(EditorColumn);
            }

            KeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star),
            };
            Grid.SetColumn(ListScrollView, 0);
        }
    }
}
