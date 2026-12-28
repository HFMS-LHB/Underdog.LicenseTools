using System.ComponentModel;

using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class LicensePage : ContentPage
{
    private const double DesktopDualColumnBreakpoint = 880;
    private const double CompactFormBreakpoint = 600;

    private readonly LicenseViewModel _viewModel;
    private bool? _isDualColumn;
    private bool? _isCompactForm;
    private string _lastObservedLicenseCode = string.Empty;

    public LicensePage(LicenseViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
        SizeChanged += OnPageSizeChanged;
        _viewModel.Workspace.PropertyChanged += OnWorkspacePropertyChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        ApplyResponsiveLayout(Width);
        await _viewModel.InitializeAsync();
        await _viewModel.SyncWorkspaceOnAppearingAsync();
        _lastObservedLicenseCode = _viewModel.Workspace.LicenseCode ?? string.Empty;
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        ApplyResponsiveLayout(Width);
    }

    private async void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LicenseWorkspace.LicenseCode))
        {
            return;
        }

        var latest = _viewModel.Workspace.LicenseCode ?? string.Empty;
        var isNewOutput = !string.IsNullOrWhiteSpace(latest)
            && !string.Equals(latest, _lastObservedLicenseCode, StringComparison.Ordinal);
        _lastObservedLicenseCode = latest;

        if (isNewOutput && _isDualColumn == false)
        {
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                await Task.Delay(60);
                await LeftScrollView.ScrollToAsync(OutputCard, ScrollToPosition.Start, animated: true);
            });
        }
    }

    private async void OnScrollToOutputTapped(object? sender, TappedEventArgs e)
    {
        if (_isDualColumn == false)
        {
            await LeftScrollView.ScrollToAsync(OutputCard, ScrollToPosition.Start, animated: true);
        }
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
                MobileStickyCtaBar.IsVisible = false;
                DesktopGenerateButton.IsVisible = true;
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

                MobileStickyCtaBar.IsVisible = true;
                DesktopGenerateButton.IsVisible = false;
                WorkspaceGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                };
                Grid.SetColumn(LeftScrollView, 0);
            }
        }

        var isCompact = width < CompactFormBreakpoint;
        if (_isCompactForm != isCompact)
        {
            _isCompactForm = isCompact;
            ApplyCompactFormGrids(isCompact);
        }
    }

    private void ApplyCompactFormGrids(bool isCompact)
    {
        if (isCompact)
        {
            // 产品与客户：单列全宽堆叠，彻底避免手机端截断
            ProductCustomerGrid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star)];
            ProductCustomerGrid.RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            ];
            ProductCustomerGrid.RowSpacing = 8;

            SetGridPos(ProductSchemeLabel, 0, 0);
            SetGridPos(ProfilePickerControl, 1, 0);
            SetGridPos(ActiveProductCodeLabel, 2, 0);
            SetGridPos(FreeProductEntry, 2, 0);
            SetGridPos(CustomerHeaderGrid, 3, 0);
            CustomerHeaderGrid.Margin = new Thickness(0, 6, 0, 0);
            SetGridPos(CustomerPickerControl, 4, 0);
            SetGridPos(BatchRenewalCustomerHint, 4, 0);
            SetGridPos(ManualCustomerEntry, 5, 0);

            ApplyTwoFieldGrid(TableColumnPickersGrid, TableMachineColPanel, TableLabelColPanel, compact: true);
            ApplyTwoFieldGrid(DateRangeGrid, StartDatePanel, EndDatePanel, compact: true);
            ApplyTwoFieldGrid(LicenseTypeWarnGrid, LicenseTypePanel, WarnDaysPanel, compact: true);
        }
        else
        {
            ProductCustomerGrid.ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            ];
            ProductCustomerGrid.RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            ];
            ProductCustomerGrid.RowSpacing = 6;

            SetGridPos(ProductSchemeLabel, 0, 0);
            SetGridPos(CustomerHeaderGrid, 0, 1);
            CustomerHeaderGrid.Margin = new Thickness(0);
            SetGridPos(ProfilePickerControl, 1, 0);
            SetGridPos(CustomerPickerControl, 1, 1);
            SetGridPos(BatchRenewalCustomerHint, 1, 1);
            SetGridPos(ActiveProductCodeLabel, 2, 0);
            SetGridPos(FreeProductEntry, 2, 0);
            SetGridPos(ManualCustomerEntry, 2, 1);

            ApplyTwoFieldGrid(TableColumnPickersGrid, TableMachineColPanel, TableLabelColPanel, compact: false);
            ApplyTwoFieldGrid(DateRangeGrid, StartDatePanel, EndDatePanel, compact: false);
            ApplyTwoFieldGrid(LicenseTypeWarnGrid, LicenseTypePanel, WarnDaysPanel, compact: false);
        }
    }

    private static void ApplyTwoFieldGrid(Grid grid, View first, View second, bool compact)
    {
        if (compact)
        {
            grid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star)];
            grid.RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            ];
            SetGridPos(first, 0, 0);
            SetGridPos(second, 1, 0);
        }
        else
        {
            grid.ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            ];
            grid.RowDefinitions = [new RowDefinition(GridLength.Auto)];
            SetGridPos(first, 0, 0);
            SetGridPos(second, 0, 1);
        }
    }

    private static void SetGridPos(BindableObject view, int row, int column)
    {
        Grid.SetRow(view, row);
        Grid.SetColumn(view, column);
    }
}
