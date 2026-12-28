using System.ComponentModel;

using Underdog.LicenseGenerator.Maui.ViewModels;
using Underdog.LicenseGenerator.Maui.Views.Controls;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class DirectoryPage : ContentPage
{
    private const double DualColumnBreakpoint = 860;
    private const double CompactFormBreakpoint = 600;

    private readonly DirectoryViewModel _viewModel;
    private bool? _isDualColumn;
    private bool? _isCompactForm;
    private MobileDetailHostPage? _mobileEditorPage;
    private bool _hadSelectedCustomerWhenOpened;
    private bool _hadSelectedProfileWhenOpened;

    public DirectoryPage(DirectoryViewModel viewModel)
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
        if (_mobileEditorPage == null)
        {
            return;
        }

        if (e.PropertyName == nameof(DirectoryViewModel.HasSelectedCustomer)
            && _hadSelectedCustomerWhenOpened
            && !_viewModel.HasSelectedCustomer)
        {
            await CloseMobileEditorIfOpenAsync();
        }
        else if (e.PropertyName == nameof(DirectoryViewModel.HasSelectedProfile)
            && _hadSelectedProfileWhenOpened
            && !_viewModel.HasSelectedProfile)
        {
            await CloseMobileEditorIfOpenAsync();
        }
    }

    private async void OnCustomerItemTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not CustomerListItem item)
        {
            return;
        }

        await _viewModel.SelectCustomerCommand.ExecuteAsync(item);
        if (_isDualColumn == false && _viewModel.HasSelectedCustomer)
        {
            _hadSelectedCustomerWhenOpened = true;
            _hadSelectedProfileWhenOpened = false;
            await OpenMobileEditorAsync("客户档案", nameof(DirectoryViewModel.CustomerEditorTitle));
        }
    }

    private async void OnProfileItemTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not ProductProfileListItem item)
        {
            return;
        }

        await _viewModel.SelectProfileCommand.ExecuteAsync(item);
        if (_isDualColumn == false && _viewModel.HasSelectedProfile)
        {
            _hadSelectedCustomerWhenOpened = false;
            _hadSelectedProfileWhenOpened = true;
            await OpenMobileEditorAsync("产品方案", nameof(DirectoryViewModel.ProfileEditorTitle));
        }
    }

    private async void OnNewCustomerClicked(object? sender, EventArgs e)
    {
        await _viewModel.NewCustomerCommand.ExecuteAsync(null);
        if (_isDualColumn == false && !_viewModel.HasSelectedCustomer)
        {
            _hadSelectedCustomerWhenOpened = false;
            _hadSelectedProfileWhenOpened = false;
            await OpenMobileEditorAsync("新建客户", nameof(DirectoryViewModel.CustomerEditorTitle));
        }
    }

    private async void OnNewProfileClicked(object? sender, EventArgs e)
    {
        await _viewModel.NewProfileCommand.ExecuteAsync(null);
        if (_isDualColumn == false && !_viewModel.HasSelectedProfile)
        {
            _hadSelectedCustomerWhenOpened = false;
            _hadSelectedProfileWhenOpened = false;
            await OpenMobileEditorAsync("新建产品方案", nameof(DirectoryViewModel.ProfileEditorTitle));
        }
    }

    private async Task OpenMobileEditorAsync(string fallbackTitle, string titleBindingPath)
    {
        if (_mobileEditorPage != null)
        {
            return;
        }

        var host = new MobileDetailHostPage(
            fallbackTitle,
            titleBindingPath,
            EditorColumn,
            _viewModel,
            onClosed: () => _mobileEditorPage = null);
        _mobileEditorPage = host;
        await Navigation.PushAsync(host);
    }

    private async Task CloseMobileEditorIfOpenAsync()
    {
        var host = _mobileEditorPage;
        if (host == null)
        {
            return;
        }

        _mobileEditorPage = null;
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
        if (_isDualColumn != useDual)
        {
            _isDualColumn = useDual;
            if (useDual)
            {
                if (_mobileEditorPage != null)
                {
                    _ = CloseMobileEditorIfOpenAsync();
                }

                MobileDetailHostPage.DetachFromParent(EditorColumn);
                ListColumn.Padding = new Thickness(20, 14, 12, 24);
                EditorColumn.Padding = new Thickness(8, 14, 20, 24);
                EditorScrollView.Content = EditorColumn;
                EditorScrollView.IsVisible = true;
                DirectoryGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(new GridLength(0.75, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(1.25, GridUnitType.Star)),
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

                ListColumn.Padding = new Thickness(16, 12, 16, 24);
                DirectoryGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                };
                Grid.SetColumn(ListScrollView, 0);
            }
        }

        var isCompact = width < CompactFormBreakpoint;
        if (_isCompactForm != isCompact)
        {
            _isCompactForm = isCompact;
            ApplyTwoFieldGrid(CustomerBasicGrid, CustomerNamePanel, CustomerContactPanel, isCompact);
            ApplyTwoFieldGrid(ProfileBasicGrid, ProfileNamePanel, ProfileCodePanel, isCompact);
            ApplyTwoFieldGrid(ProfileKeyNotesGrid, ProfileDefaultKeyPanel, ProfileNotesPanel, isCompact);
            ApplyTwoFieldGrid(ProfilePolicyWarnGrid, ProfilePolicyPanel, ProfileWarnDaysPanel, isCompact);
            ApplyActionRow(CustomerActionsGrid, CustomerPrimaryActions, DeleteCustomerButton, isCompact);
            ApplyActionRow(ProfileActionsGrid, ProfilePrimaryActions, DeleteProfileButton, isCompact);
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
            Grid.SetRow(first, 0);
            Grid.SetColumn(first, 0);
            Grid.SetRow(second, 1);
            Grid.SetColumn(second, 0);
        }
        else
        {
            grid.ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            ];
            grid.RowDefinitions = [new RowDefinition(GridLength.Auto)];
            Grid.SetRow(first, 0);
            Grid.SetColumn(first, 0);
            Grid.SetRow(second, 0);
            Grid.SetColumn(second, 1);
        }
    }

    private static void ApplyActionRow(Grid grid, View primaryActions, Button dangerButton, bool compact)
    {
        if (compact)
        {
            grid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star)];
            grid.RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            ];
            Grid.SetRow(primaryActions, 0);
            Grid.SetColumn(primaryActions, 0);
            Grid.SetRow(dangerButton, 1);
            Grid.SetColumn(dangerButton, 0);
            dangerButton.HorizontalOptions = LayoutOptions.Fill;
        }
        else
        {
            grid.ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            ];
            grid.RowDefinitions = [new RowDefinition(GridLength.Auto)];
            Grid.SetRow(primaryActions, 0);
            Grid.SetColumn(primaryActions, 0);
            Grid.SetRow(dangerButton, 0);
            Grid.SetColumn(dangerButton, 1);
            dangerButton.HorizontalOptions = LayoutOptions.End;
        }
    }
}
