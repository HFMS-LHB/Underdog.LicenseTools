using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class ToolsPage : ContentPage
{
    private const double DualColumnBreakpoint = 860;
    private const double CompactFormBreakpoint = 600;

    private readonly ToolsViewModel _viewModel;
    private bool? _isDualColumn;
    private bool? _isCompactForm;

    public ToolsPage(ToolsViewModel viewModel)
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
        if (_isDualColumn != useDual)
        {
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

        var isCompact = width < CompactFormBreakpoint;
        if (_isCompactForm != isCompact)
        {
            _isCompactForm = isCompact;
            if (isCompact)
            {
                VerifyOptionsGrid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star)];
                VerifyOptionsGrid.RowDefinitions =
                [
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Auto),
                ];
                Grid.SetRow(VerifyKeyPanel, 0);
                Grid.SetColumn(VerifyKeyPanel, 0);
                Grid.SetRow(VerifyMachinePanel, 1);
                Grid.SetColumn(VerifyMachinePanel, 0);
            }
            else
            {
                VerifyOptionsGrid.ColumnDefinitions =
                [
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                ];
                VerifyOptionsGrid.RowDefinitions = [new RowDefinition(GridLength.Auto)];
                Grid.SetRow(VerifyKeyPanel, 0);
                Grid.SetColumn(VerifyKeyPanel, 0);
                Grid.SetRow(VerifyMachinePanel, 0);
                Grid.SetColumn(VerifyMachinePanel, 1);
            }
        }
    }
}
