using System.ComponentModel;

using Underdog.LicenseGenerator.Maui.ViewModels;
using Underdog.LicenseGenerator.Maui.Views.Controls;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class LedgerPage : ContentPage
{
    private const double DualColumnBreakpoint = 880;
    private readonly LedgerViewModel _viewModel;
    private bool? _isDualColumn;
    private MobileDetailHostPage? _mobileDetailPage;

    public LedgerPage(LedgerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
        SizeChanged += OnPageSizeChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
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

    private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LedgerViewModel.HasSelectedRecord)
            && !_viewModel.HasSelectedRecord
            && _mobileDetailPage != null)
        {
            await CloseMobileDetailIfOpenAsync();
        }
    }

    private async void OnRecordItemTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not LedgerRecordItem item)
        {
            return;
        }

        _viewModel.SelectItemCommand.Execute(item);

        if (_isDualColumn == false && _viewModel.HasSelectedRecord)
        {
            await OpenMobileDetailAsync();
        }
    }

    private async Task OpenMobileDetailAsync()
    {
        if (_mobileDetailPage != null)
        {
            return;
        }

        var host = new MobileDetailHostPage(
            "台账详情",
            nameof(LedgerViewModel.DetailTitle),
            DetailColumn,
            _viewModel,
            onClosed: () => _mobileDetailPage = null);
        _mobileDetailPage = host;
        await Navigation.PushAsync(host);
    }

    private async Task CloseMobileDetailIfOpenAsync()
    {
        var host = _mobileDetailPage;
        if (host == null)
        {
            return;
        }

        _mobileDetailPage = null;
        host.DetachContent();
        if (Navigation?.NavigationStack?.Contains(host) == true)
        {
            await Navigation.PopAsync();
        }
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
            if (_mobileDetailPage != null)
            {
                _ = CloseMobileDetailIfOpenAsync();
            }

            MobileDetailHostPage.DetachFromParent(DetailColumn);
            ListHeaderContainer.Padding = new Thickness(20, 14, 12, 10);
            DetailColumn.Padding = new Thickness(8, 14, 20, 24);
            DetailScrollView.Content = DetailColumn;
            DetailScrollView.IsVisible = true;
            LedgerGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(new GridLength(0.95, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1.05, GridUnitType.Star)),
            };
            Grid.SetColumn(ListPaneGrid, 0);
            Grid.SetColumn(DetailScrollView, 1);

            // 宽屏：顶部筛选条恢复单行左右排布
            FilterBarGrid.ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            ];
            FilterBarGrid.RowDefinitions = [new RowDefinition(GridLength.Auto)];
            Grid.SetRow(ViewSwitchPanel, 0);
            Grid.SetColumn(ViewSwitchPanel, 0);
            Grid.SetRow(ExpiryFilterScroll, 0);
            Grid.SetColumn(ExpiryFilterScroll, 1);
            ExpiryFilterScroll.HorizontalOptions = LayoutOptions.End;
        }
        else
        {
            DetailScrollView.IsVisible = false;
            if (DetailScrollView.Content == DetailColumn)
            {
                DetailScrollView.Content = null;
            }

            ListHeaderContainer.Padding = new Thickness(16, 12, 16, 10);
            LedgerGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star),
            };
            Grid.SetColumn(ListPaneGrid, 0);

            // 窄屏：视图切换在上，到期筛选在下（单行横向滚动）
            FilterBarGrid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star)];
            FilterBarGrid.RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            ];
            Grid.SetRow(ViewSwitchPanel, 0);
            Grid.SetColumn(ViewSwitchPanel, 0);
            Grid.SetRow(ExpiryFilterScroll, 1);
            Grid.SetColumn(ExpiryFilterScroll, 0);
            ExpiryFilterScroll.HorizontalOptions = LayoutOptions.Fill;
        }
    }
}
