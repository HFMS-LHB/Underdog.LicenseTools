using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Maui.Services;
using Underdog.LicenseClient;

#if WINDOWS
using Client = Underdog.LicenseClient.LicenseClient;
#endif

namespace Underdog.LicenseGenerator.Maui.ViewModels;

/// <summary>
/// 机器码页：Windows 端读取本机硬件并生成机器码；Android 端不采集硬件，只提示使用客户机器码。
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

        MatchRequirements = new ObservableCollection<MatchRequirementOption>
        {
            new(-1, "自动 N-1 容错（推荐）"),
            new(0, "全部一致（严格）"),
            new(2, "至少 2 项"),
            new(1, "至少 1 项"),
        };

        SelectedMatchRequirement = MatchRequirements[0];
        HardwareInfoText = string.Empty;
    }

    public LicenseWorkspace Workspace { get; }

    public bool IsSupported => OperatingSystem.IsWindows();

    public ObservableCollection<HardwareOptionItem> HardwareItems { get; }

    public ObservableCollection<MatchRequirementOption> MatchRequirements { get; }

    [ObservableProperty]
    public partial MatchRequirementOption? SelectedMatchRequirement { get; set; }

    [ObservableProperty]
    public partial string HardwareInfoText { get; set; }

    public HardwareComponent SelectedComponents
        => HardwareItems
            .Where(item => item.IsSelected)
            .Aggregate(HardwareComponent.None, (current, item) => current | item.Component);

    public async Task InitializeAsync()
    {
        if (IsSupported && HardwareInfoText.Length == 0)
        {
            await RefreshHardwareAsync();
        }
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
            HardwareInfoText = detail?.ToDisplayString() ?? "机器码解析失败。";
            SetStatus(
                $"机器码已生成，参与硬件 {detail?.Components.Count ?? 0} 项。",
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
        SetStatus("Android 端不支持采集本机硬件；请使用客户 Windows 机器码。", StatusKind.Warning);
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

            if (all.Count == 0 || all.All(item => !item.IsAvailable))
            {
                HardwareInfoText = "没有采集到硬件信息。";
                SetStatus("读取硬件失败。", StatusKind.Error);
                return;
            }

            HardwareInfoText = FormatHardwareInfo(all);
            SetStatus(
                $"已读取 {all.Count(item => item.IsAvailable)}/{all.Count} 项硬件。",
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
        SetStatus("Android 端不支持采集本机硬件；请使用客户 Windows 机器码。", StatusKind.Warning);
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
            HardwareInfoText = detail?.ToDisplayString() ?? "无法解析机器码。";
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
        SetStatus("机器码已复制到剪贴板。", StatusKind.Info);
    }

    [RelayCommand]
    private void SelectRecommended()
    {
        foreach (var item in HardwareItems)
        {
            item.IsSelected = item.IsDefault;
        }

        SetStatus("已选择推荐的稳定硬件组合。", StatusKind.Info);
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
            RequiredMatchCount = SelectedMatchRequirement?.Value ?? 0,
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
}
