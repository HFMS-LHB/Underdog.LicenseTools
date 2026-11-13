using Microsoft.Extensions.DependencyInjection;

using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class SettingsPage : ContentPage
{
    private readonly IServiceProvider _services;

    public SettingsPage(SettingsViewModel viewModel, IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
        BindingContext = viewModel;
    }

    private async void OnBackupClicked(object? sender, EventArgs e)
    {
        var page = _services.GetRequiredService<BackupPage>();
        await Navigation.PushAsync(page);
    }
}
