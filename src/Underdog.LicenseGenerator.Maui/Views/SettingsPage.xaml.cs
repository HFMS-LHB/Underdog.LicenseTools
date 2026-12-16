using Microsoft.Extensions.DependencyInjection;

using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class SettingsPage : ContentPage
{
    private readonly SettingsViewModel _viewModel;
    private readonly IServiceProvider _services;

    public SettingsPage(SettingsViewModel viewModel, IServiceProvider services)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _services = services;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.RefreshSummaryAsync();
    }

    private async void OnBackupClicked(object? sender, EventArgs e)
    {
        var page = _services.GetRequiredService<BackupPage>();
        await Navigation.PushAsync(page);
    }

    private async void OnAboutClicked(object? sender, EventArgs e)
    {
        if (OperatingSystem.IsWindows())
        {
            await AppShell.NavigateToSectionAsync("about");
            return;
        }

        var aboutVm = _services.GetRequiredService<AboutViewModel>();
        await Navigation.PushAsync(new AboutPage(aboutVm));
    }
}
