using System.ComponentModel;

namespace Underdog.LicenseGenerator.Maui.Views.Controls;

/// <summary>
/// 移动端（窄屏）主从详情/编辑承载页：直接复用心智一致的右侧栏可视树，
/// 通过 Shell 原生 Push 导航提供返回手势、独立标题栏与状态提示，零 XAML 重复且保持桌面端双栏无回归。
/// </summary>
public sealed class MobileDetailHostPage : ContentPage
{
    private readonly ScrollView _scrollView;
    private readonly View _detailView;
    private readonly Action? _onClosed;
    private bool _detached;

    public MobileDetailHostPage(
        string fallbackTitle,
        string? titleBindingPath,
        View detailView,
        object bindingContext,
        Action? onClosed = null)
    {
        _detailView = detailView;
        _onClosed = onClosed;
        BindingContext = bindingContext;
        Title = fallbackTitle;

        if (!string.IsNullOrWhiteSpace(titleBindingPath))
        {
            this.SetBinding(TitleProperty, new Binding(titleBindingPath));
        }

        DetachFromParent(detailView);
        if (detailView is Layout layout)
        {
            layout.Padding = new Thickness(16, 14, 16, 28);
        }

        _scrollView = new ScrollView { Content = detailView };

        var banner = new StatusBanner();
        banner.SetBinding(StatusBanner.MessageProperty, new Binding("StatusMessage"));
        banner.SetBinding(StatusBanner.KindProperty, new Binding("StatusKind"));
        banner.SetBinding(StatusBanner.DismissCommandProperty, new Binding("ClearStatusCommand"));

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
            },
        };
        root.Add(_scrollView, 0, 0);
        root.Add(banner, 0, 1);

        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
#if ANDROID
        MainActivity.SyncSystemBars();
#endif
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        // 仅在真正被 Pop 出导航栈时卸载视图（避免打开系统文件选择器时误拆）
        var stillInStack = Navigation?.NavigationStack?.Contains(this) == true;
        if (!stillInStack)
        {
            DetachContent();
        }
    }

    public void DetachContent()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        if (_scrollView.Content == _detailView)
        {
            _scrollView.Content = null;
        }

        _onClosed?.Invoke();
    }

    public static void DetachFromParent(View view)
    {
        switch (view.Parent)
        {
            case ScrollView sv when sv.Content == view:
                sv.Content = null;
                break;
            case ContentView cv when cv.Content == view:
                cv.Content = null;
                break;
            case Border border when border.Content == view:
                border.Content = null;
                break;
            case Layout layout:
                layout.Children.Remove(view);
                break;
        }
    }
}
