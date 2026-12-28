using System.ComponentModel;

using Underdog.LicenseGenerator.Maui.ViewModels;
using Underdog.LicenseGenerator.Maui.Views.Controls;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class KeysPage : ContentPage
{
    private const double DualColumnBreakpoint = 860;
    private const double CompactFormBreakpoint = 600;

    private readonly KeysViewModel _viewModel;
    private bool? _isDualColumn;
    private bool? _isCompactForm;
    private MobileDetailHostPage? _mobileEditorPage;
    private bool _hadSelectedRecordWhenOpened;

    public KeysPage(KeysViewModel viewModel)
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
        if (e.PropertyName == nameof(KeysViewModel.HasSelectedRecord)
            && _hadSelectedRecordWhenOpened
            && !_viewModel.HasSelectedRecord
            && _mobileEditorPage != null)
        {
            await CloseMobileEditorIfOpenAsync();
        }
    }

    private async void OnKeyItemTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not KeyRecordItem item)
        {
            return;
        }

        await _viewModel.SelectItemCommand.ExecuteAsync(item);
        if (_isDualColumn == false && _viewModel.HasSelectedRecord)
        {
            _hadSelectedRecordWhenOpened = true;
            await OpenMobileEditorAsync("密钥详情");
        }
    }

    private async void OnNewKeyClicked(object? sender, EventArgs e)
    {
        await _viewModel.NewKeyCommand.ExecuteAsync(null);
        if (_isDualColumn == false && !_viewModel.HasSelectedRecord)
        {
            _hadSelectedRecordWhenOpened = false;
            await OpenMobileEditorAsync("新建密钥");
        }
    }

    private async Task OpenMobileEditorAsync(string fallbackTitle)
    {
        if (_mobileEditorPage != null)
        {
            return;
        }

        var host = new MobileDetailHostPage(
            fallbackTitle,
            nameof(KeysViewModel.EditorTitleText),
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

                ListColumn.Padding = new Thickness(16, 14, 16, 24);
                KeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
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
            if (isCompact)
            {
                KeyActionsGrid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star)];
                KeyActionsGrid.RowDefinitions =
                [
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Auto),
                ];
                Grid.SetRow(KeyPrimaryActions, 0);
                Grid.SetColumn(KeyPrimaryActions, 0);
                Grid.SetRow(DeleteKeyButton, 1);
                Grid.SetColumn(DeleteKeyButton, 0);
                DeleteKeyButton.HorizontalOptions = LayoutOptions.Fill;
            }
            else
            {
                KeyActionsGrid.ColumnDefinitions =
                [
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                ];
                KeyActionsGrid.RowDefinitions = [new RowDefinition(GridLength.Auto)];
                Grid.SetRow(KeyPrimaryActions, 0);
                Grid.SetColumn(KeyPrimaryActions, 0);
                Grid.SetRow(DeleteKeyButton, 0);
                Grid.SetColumn(DeleteKeyButton, 1);
                DeleteKeyButton.HorizontalOptions = LayoutOptions.End;
            }
        }
    }
}
