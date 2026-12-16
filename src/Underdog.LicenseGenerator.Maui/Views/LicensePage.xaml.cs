using Underdog.LicenseGenerator.Maui.ViewModels;

namespace Underdog.LicenseGenerator.Maui.Views;

public partial class LicensePage : ContentPage
{
    private const double DesktopDualColumnBreakpoint = 920;
    private const double ThreeColumnMetaBreakpoint = 560;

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
                WorkspaceGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(new GridLength(1.45, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                };
                WorkspaceGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition(GridLength.Auto),
                };
                Grid.SetRow(LeftColumn, 0);
                Grid.SetColumn(LeftColumn, 0);
                Grid.SetRow(RightColumn, 0);
                Grid.SetColumn(RightColumn, 1);
            }
            else
            {
                WorkspaceGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                };
                WorkspaceGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Auto),
                };
                Grid.SetRow(LeftColumn, 0);
                Grid.SetColumn(LeftColumn, 0);
                Grid.SetRow(RightColumn, 1);
                Grid.SetColumn(RightColumn, 0);
            }
        }

        // 左栏内部“范围/类型/预警天数”在宽布局三列并排，窄屏自动切 2+1 防截断。
        var effectiveFormWidth = useDual ? width * 0.58 : width;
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
