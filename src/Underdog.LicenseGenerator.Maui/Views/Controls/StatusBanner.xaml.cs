using System.Windows.Input;

using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views.Controls;

public partial class StatusBanner : ContentView
{
    public static readonly BindableProperty MessageProperty = BindableProperty.Create(
        nameof(Message),
        typeof(string),
        typeof(StatusBanner),
        string.Empty,
        propertyChanged: (bindable, _, newValue) => ((StatusBanner)bindable).OnMessageChanged(newValue as string));

    public static readonly BindableProperty KindProperty = BindableProperty.Create(
        nameof(Kind),
        typeof(StatusKind),
        typeof(StatusBanner),
        StatusKind.Info,
        propertyChanged: (bindable, _, _) => ((StatusBanner)bindable).ApplyVisualTheme());

    public static readonly BindableProperty DismissCommandProperty = BindableProperty.Create(
        nameof(DismissCommand),
        typeof(ICommand),
        typeof(StatusBanner));

    public StatusBanner()
    {
        InitializeComponent();
        ApplyVisualTheme();
        if (Application.Current != null)
        {
            Application.Current.RequestedThemeChanged += OnRequestedThemeChanged;
        }
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public StatusKind Kind
    {
        get => (StatusKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public ICommand? DismissCommand
    {
        get => (ICommand?)GetValue(DismissCommandProperty);
        set => SetValue(DismissCommandProperty, value);
    }

    private void OnMessageChanged(string? message)
    {
        MessageLabel.Text = message ?? string.Empty;
        IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    private void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e)
    {
        ApplyVisualTheme();
    }

    private void OnCloseClicked(object? sender, EventArgs e)
    {
        if (DismissCommand?.CanExecute(null) == true)
        {
            DismissCommand.Execute(null);
        }
        else
        {
            Message = string.Empty;
        }
    }

    private void ApplyVisualTheme()
    {
        var isDark = (Application.Current?.RequestedTheme ?? AppTheme.Light) == AppTheme.Dark;
        var suffix = isDark ? "Dark" : "Light";

        var (prefix, icon) = Kind switch
        {
            StatusKind.Success => ("Success", "✓"),
            StatusKind.Warning => ("Warning", "⚠"),
            StatusKind.Error => ("Error", "✕"),
            _ => ("Info", "ℹ"),
        };

        var bg = LookupColor($"{prefix}Bg{suffix}", isDark ? Color.FromArgb("#172554") : Color.FromArgb("#EFF6FF"));
        var border = LookupColor($"{prefix}Border{suffix}", isDark ? Color.FromArgb("#1D4ED8") : Color.FromArgb("#BFDBFE"));
        var fg = LookupColor($"{prefix}Fg{suffix}", isDark ? Color.FromArgb("#93C5FD") : Color.FromArgb("#1E40AF"));

        BannerBorder.BackgroundColor = bg;
        BannerBorder.Stroke = new SolidColorBrush(border);
        IconLabel.Text = icon;
        IconLabel.TextColor = fg;
        MessageLabel.TextColor = fg;
        CloseButton.TextColor = fg;
    }

    private static Color LookupColor(string key, Color fallback)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color)
        {
            return color;
        }

        return fallback;
    }
}
