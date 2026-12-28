using Android.App;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.Core.View;
using AndroidX.DrawerLayout.Widget;
using Google.Android.Material.AppBar;
using AColor = Android.Graphics.Color;
using AView = Android.Views.View;
using MauiApp = Microsoft.Maui.Controls.Application;

namespace Underdog.LicenseGenerator.Maui;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    private static readonly AColor StatusBarLight = AColor.Rgb(255, 255, 255);
    private static readonly AColor NavBarLight = AColor.Rgb(255, 255, 255);
    private static readonly AColor StatusBarDark = AColor.Rgb(19, 28, 46);   // #131C2E (SurfaceDark)
    private static readonly AColor NavBarDark = AColor.Rgb(11, 17, 32);      // #0B1120 (CanvasDark)

    private static WeakReference<MainActivity>? s_current;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        s_current = new WeakReference<MainActivity>(this);
        ApplySystemBars();
        Window?.DecorView?.Post(ApplySystemBars);
    }

    protected override void OnResume()
    {
        base.OnResume();
        s_current = new WeakReference<MainActivity>(this);
        ApplySystemBars();
        Window?.DecorView?.Post(ApplySystemBars);
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        ApplySystemBars();
        Window?.DecorView?.Post(ApplySystemBars);
    }

    public static void SyncSystemBars()
    {
        if (s_current != null && s_current.TryGetTarget(out var activity) && !activity.IsFinishing && !activity.IsDestroyed)
        {
            activity.RunOnUiThread(() =>
            {
                activity.ApplySystemBars();
                activity.Window?.DecorView?.Post(activity.ApplySystemBars);
            });
        }
    }

    public void ApplySystemBars()
    {
        var window = Window;
        if (window == null)
        {
            return;
        }

        var isDark = ResolveIsDarkTheme();
        var statusBg = isDark ? StatusBarDark : StatusBarLight;
        var navBg = isDark ? NavBarDark : NavBarLight;

        window.AddFlags(WindowManagerFlags.DrawsSystemBarBackgrounds);
#pragma warning disable CA1422 // API 24–34 仍需显式设置系统栏底色
        window.SetStatusBarColor(statusBg);
        window.SetNavigationBarColor(navBg);
#pragma warning restore CA1422

        if (window.DecorView is { } decorView)
        {
            decorView.SetBackgroundColor(statusBg);
            var controller = WindowCompat.GetInsetsController(window, decorView);
            if (controller != null)
            {
                controller.AppearanceLightStatusBars = !isDark;
                controller.AppearanceLightNavigationBars = !isDark;
            }

            ApplyChromeColors(decorView, statusBg);
        }
    }

    private bool ResolveIsDarkTheme()
    {
        var userTheme = MauiApp.Current?.UserAppTheme ?? AppTheme.Unspecified;
        if (userTheme == AppTheme.Dark)
        {
            return true;
        }

        if (userTheme == AppTheme.Light)
        {
            return false;
        }

        var uiMode = Resources?.Configuration?.UiMode ?? UiMode.NightUndefined;
        return (uiMode & UiMode.NightMask) == UiMode.NightYes;
    }

    private static void ApplyChromeColors(AView root, AColor surfaceColor)
    {
        switch (root)
        {
            case DrawerLayout drawer:
                drawer.SetStatusBarBackgroundColor(surfaceColor);
                for (var i = 0; i < drawer.ChildCount; i++)
                {
                    if (drawer.GetChildAt(i) is { } drawerChild
                        && drawerChild.LayoutParameters is DrawerLayout.LayoutParams lp
                        && lp.Gravity != 0)
                    {
                        drawerChild.SetBackgroundColor(surfaceColor);
                    }
                }
                break;

            case CoordinatorLayout coordinator:
                coordinator.SetStatusBarBackgroundColor(surfaceColor);
                break;

            case AppBarLayout appBar:
                appBar.SetBackgroundColor(surfaceColor);
                break;
        }

        if (root.Id == Resource.Id.navigationlayout_appbar)
        {
            root.SetBackgroundColor(surfaceColor);
        }

        if (root is ViewGroup group)
        {
            for (var i = 0; i < group.ChildCount; i++)
            {
                if (group.GetChildAt(i) is { } child)
                {
                    ApplyChromeColors(child, surfaceColor);
                }
            }
        }
    }
}
