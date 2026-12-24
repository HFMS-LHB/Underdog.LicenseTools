using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class LicensePage : ContentPage
{
    private const double DesktopDualColumnBreakpoint = 880;
    private const double ThreeColumnMetaBreakpoint = 520;

    private readonly LicenseViewModel _viewModel;
    private bool? _isDualColumn;
    private bool? _isThreeColMeta;

    public LicensePage(LicenseViewModel viewModel)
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
        await _viewModel.RefreshKeyRecordsAsync();
        await _viewModel.RefreshDirectoryContextAsync();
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

        var useDual = width >= DesktopDualColumnBreakpoint;
        if (_isDualColumn != useDual)
        {
            _isDualColumn = useDual;
            if (useDual)
            {
                // 桌面双栏：左栏与右栏各自独立滚动，右侧签发检查单和生成按钮始终停靠在视口内。
                if (LeftColumn.Children.Contains(RightColumn))
                {
                    LeftColumn.Children.Remove(RightColumn);
                }

                RightColumn.Padding = new Thickness(12, 16, 20, 24);
                LeftColumn.Padding = new Thickness(20, 16, 16, 24);
                RightScrollView.Content = RightColumn;
                RightScrollView.IsVisible = true;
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
                // 窄屏/移动端：合并进单个 ScrollView 顺畅上下滚动。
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

                WorkspaceGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                };
                Grid.SetColumn(LeftScrollView, 0);
            }
        }

        // 左栏内部“范围/类型/预警天数”在宽布局三列并排，窄屏切 2+1。
        var effectiveFormWidth = useDual ? width * 0.56 : width;
        var useThreeCol = effectiveFormWidth >= ThreeColumnMetaBreakpoint;
        if (_isThreeColMeta != useThreeCol)
        {
            _isThreeColMeta = useThreeCol;
            if (useThreeCol)
            {
                MetaGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                };
                MetaGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition(GridLength.Auto),
                };
                Grid.SetRow(WarnDaysCell, 0);
                Grid.SetColumn(WarnDaysCell, 2);
                Grid.SetColumnSpan(WarnDaysCell, 1);
            }
            else
            {
                MetaGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                };
                MetaGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Auto),
                };
                Grid.SetRow(WarnDaysCell, 1);
                Grid.SetColumn(WarnDaysCell, 0);
                Grid.SetColumnSpan(WarnDaysCell, 2);
            }
        }
    }
}
