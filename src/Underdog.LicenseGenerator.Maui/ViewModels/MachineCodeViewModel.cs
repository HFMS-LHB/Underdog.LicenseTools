using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Maui.Services;

#if WINDOWS
using Client = Underdog.LicenseClient.LicenseClient;
#endif

namespace Underdog.LicenseGenerator.Maui.ViewModels;

/// <summary>
/// 本机机器码页（Windows 桌面端）：读取本机硬件并生成 UGM3 机器码，支持一键带入授权签发页。
/// </summary>
public partial class MachineCodeViewModel : ViewModelBase
{
    private readonly IFileService _files;

    public MachineCodeViewModel(IFileService files, LicenseWorkspace workspace)
    {
        _files = files;
        Workspace = workspace;

        HardwareItems = new ObservableCollection<HardwareOptionItem>(
            HardwareComponentCatalog.All.Select(d => new HardwareOptionItem(d, d.IsDefault)));

        foreach (var item in HardwareItems)
        {
            item.PropertyChanged += OnHardwareItemPropertyChanged;
        }

        MatchRequirements = new ObservableCollection<MatchRequirementOption>
        {
            new(-1, "自动 N-1 容错（推荐）"),
            new(0, "全部一致（严格）"),
            new(2, "至少 2 项"),
            new(1, "至少 1 项"),
        };

        SelectedMatchRequirement = MatchRequirements[0];
        LocalHardwareInfoText = string.Empty;
        ParsedMachineCodeText = string.Empty;
        SelectionRuleSummary = string.Empty;

        Workspace.PropertyChanged += OnWorkspacePropertyChanged;
        UpdateSelectionRuleSummary();
        UpdateParsedSummary();
    }

    public LicenseWorkspace Workspace { get; }

    public bool IsSupported => OperatingSystem.IsWindows();

    public ObservableCollection<HardwareOptionItem> HardwareItems { get; }

    public ObservableCollection<MatchRequirementOption> MatchRequirements { get; }

    [ObservableProperty]
    public partial MatchRequirementOption? SelectedMatchRequirement { get; set; }

    [ObservableProperty]
    public partial string SelectionRuleSummary { get; set; }

    [ObservableProperty]
    public partial string LocalHardwareInfoText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasParsedMachineCode))]
    public partial string ParsedMachineCodeText { get; set; }

    public bool HasParsedMachineCode => !string.IsNullOrWhiteSpace(ParsedMachineCodeText);

    public bool HasSerialNo => !string.IsNullOrWhiteSpace(Workspace.SerialNo);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiagnosticToggleText))]
    public partial bool IsDiagnosticExpanded { get; set; }

    public string DiagnosticToggleText => IsDiagnosticExpanded
        ? "收起完整硬件诊断 ▲"
        : "展开完整硬件诊断 ▼";

    public HardwareComponent SelectedComponents
        => HardwareItems
            .Where(item => item.IsSelected)
            .Aggregate(HardwareComponent.None, (current, item) => current | item.Component);

    partial void OnSelectedMatchRequirementChanged(MatchRequirementOption? value)
    {
        UpdateSelectionRuleSummary();
    }

    private void OnHardwareItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HardwareOptionItem.IsSelected) or nameof(HardwareOptionItem.IsAvailable))
        {
            UpdateSelectionRuleSummary();
        }
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LicenseWorkspace.SerialNo))
        {
            OnPropertyChanged(nameof(HasSerialNo));
            UpdateParsedSummary();
        }
    }

    public async Task InitializeAsync()
    {
        if (IsSupported && LocalHardwareInfoText.Length == 0)
        {
            await RefreshHardwareAsync();
        }
    }

    [RelayCommand]
    private void ToggleDiagnostic()
    {
        IsDiagnosticExpanded = !IsDiagnosticExpanded;
    }

    [RelayCommand]
    private async Task GoToIssueLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.SerialNo))
        {
            SetStatus("请先生成或打开一条机器码。", StatusKind.Warning);
            return;
        }

        await AppShell.NavigateToSectionAsync("license");
    }

    [RelayCommand]
    private async Task GenerateSerialNoAsync()
    {
        if (IsBusy)
        {
            return;
        }

#if WINDOWS
        var options = BuildOptions();
        if (options == null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var serialNo = await Task.Run(() => Client.GenSerialNo(options));
            if (string.IsNullOrEmpty(serialNo))
            {
                SetStatus("生成机器码失败：没有采集到有效硬件，或当前系统不支持。", StatusKind.Error);
                return;
            }

            Workspace.SerialNo = serialNo;
            var detail = LicenseCore.GetSerialNoDetail(serialNo);
            ParsedMachineCodeText = detail?.ToDisplayString() ?? "机器码解析失败。";
            SetStatus(
                $"机器码已生成（参与硬件 {detail?.Components.Count ?? 0} 项），并已同步至“授权签发”页。",
                StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("生成机器码失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
#else
        SetStatus("当前平台不支持采集本机硬件。", StatusKind.Warning);
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private async Task RefreshHardwareAsync()
    {
        if (IsBusy)
        {
            return;
        }

#if WINDOWS
        IsBusy = true;
        SetStatus("正在读取本机硬件...", StatusKind.Info);
        try
        {
            var all = await Task.Run(
                () => Client.GetMachineInfo(
                    new HardwareOptions { Components = HardwareComponent.All }));

            foreach (var option in HardwareItems)
            {
                var found = all.FirstOrDefault(v => v.Component == option.Component);
                if (found == null)
                {
                    option.IsAvailable = false;
                    option.StatusSummary = "未采集到数据";
                }
                else if (found.IsAvailable)
                {
                    option.IsAvailable = true;
                    option.StatusSummary = TruncateValue(found.Value, 32);
                }
                else
                {
                    option.IsAvailable = false;
                    option.StatusSummary = string.IsNullOrWhiteSpace(found.Error)
                        ? "不可用"
                        : "不可用：" + TruncateValue(found.Error, 28);
                }
            }

            if (all.Count == 0 || all.All(item => !item.IsAvailable))
            {
                LocalHardwareInfoText = "没有采集到硬件信息。";
                SetStatus("读取本机硬件失败。", StatusKind.Error);
                return;
            }

            LocalHardwareInfoText = FormatHardwareInfo(all);
            UpdateSelectionRuleSummary();
            SetStatus(
                $"已读取 {all.Count(item => item.IsAvailable)}/{all.Count} 项可用硬件。",
                StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("读取硬件失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
#else
        SetStatus("当前平台不支持采集本机硬件。", StatusKind.Warning);
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private async Task OpenSerialNoAsync()
    {
        var text = await _files.PickTextFileAsync("打开机器码文件");
        if (text == null)
        {
            return;
        }

        try
        {
            var serialNo = text.Trim();
            Workspace.SerialNo = serialNo;

            var detail = LicenseCore.GetSerialNoDetail(serialNo);
            ParsedMachineCodeText = detail?.ToDisplayString() ?? "无法解析该机器码（需 UGM3. 格式）。";
            SetStatus(
                detail == null
                    ? "机器码格式无法识别。"
                    : $"已加载机器码，参与硬件 {detail.Components.Count} 项。",
                detail == null ? StatusKind.Error : StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("加载机器码失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task CopySerialNoAsync()
    {
        if (string.IsNullOrEmpty(Workspace.SerialNo))
        {
            SetStatus("没有可复制的机器码。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(Workspace.SerialNo);
        SetStatus("机器码已复制到剪贴板。", StatusKind.Success);
    }

    [RelayCommand]
    private void SelectRecommended()
    {
        foreach (var item in HardwareItems)
        {
            item.IsSelected = item.IsDefault;
        }

        SetStatus("已重置为推荐的稳定硬件组合。", StatusKind.Info);
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var item in HardwareItems)
        {
            item.IsSelected = true;
        }

        SetStatus("已选择全部硬件项。", StatusKind.Info);
    }

    private void UpdateSelectionRuleSummary()
    {
        var selected = HardwareItems.Where(i => i.IsSelected).ToList();
        var availableSelected = selected.Count(i => i.IsAvailable);
        if (selected.Count == 0)
        {
            SelectionRuleSummary = "请至少勾选 1 项硬件。";
            return;
        }

        var ruleVal = SelectedMatchRequirement?.Value ?? -1;
        var effectiveCount = ruleVal < 0
            ? (availableSelected >= 3 ? availableSelected - 1 : availableSelected)
            : (ruleVal == 0 || ruleVal >= availableSelected ? availableSelected : ruleVal);

        var unavailableCount = selected.Count - availableSelected;
        var warn = unavailableCount > 0 ? $"（其中 {unavailableCount} 项当前不可用将自动跳过）" : string.Empty;
        SelectionRuleSummary = $"已勾选 {selected.Count} 项（可用 {availableSelected} 项），生成后将要求至少匹配 {effectiveCount} 项{warn}。";
    }

    private void UpdateParsedSummary()
    {
        var firstLine = (Workspace.SerialNo ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()
            ?.Trim();
        if (string.IsNullOrWhiteSpace(firstLine))
        {
            ParsedMachineCodeText = string.Empty;
            return;
        }

        var detail = LicenseCore.GetSerialNoDetail(firstLine);
        ParsedMachineCodeText = detail?.ToDisplayString() ?? string.Empty;
    }

    private HardwareOptions? BuildOptions()
    {
        var components = SelectedComponents;
        if (components == HardwareComponent.None)
        {
            SetStatus("请至少勾选一项参与机器码的硬件。", StatusKind.Warning);
            return null;
        }

        return new HardwareOptions
        {
            Components = components,
            RequiredMatchCount = SelectedMatchRequirement?.Value ?? -1,
        };
    }

    private string FormatHardwareInfo(IReadOnlyList<HardwareComponentValue> values)
    {
        var lines = new List<string>
        {
            "* = 已勾选参与机器码",
            "编码  名称                 当前值",
            "------------------------------------------------------------",
        };

        foreach (var item in values)
        {
            var selected = HardwareItems.Any(
                option => option.Component == item.Component && option.IsSelected);
            var mark = selected ? "*" : " ";
            var value = item.IsAvailable
                ? item.Value
                : $"[未获取] {item.Error}".TrimEnd();
            lines.Add($"{mark} [{item.Code,-4}] {item.DisplayName,-16} = {value}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string TruncateValue(string? text, int maxLength)
        => string.IsNullOrEmpty(text)
            ? string.Empty
            : (text.Length <= maxLength ? text : text[..(maxLength - 1)] + "…");
}
