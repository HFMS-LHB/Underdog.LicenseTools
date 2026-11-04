using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Services;

using Wpf.Ui.Controls;

using Client = Underdog.LicenseClient.LicenseClient;

namespace Underdog.LicenseGenerator.ViewModels
{
    /// <summary>
    /// 机器码页：硬件组合选择、硬件信息读取、机器码生成与导入。
    /// </summary>
    public partial class MachineCodeViewModel : ViewModelBase
    {
        private readonly IDialogService _dialogs;

        public MachineCodeViewModel(IDialogService dialogs, LicenseWorkspace workspace)
        {
            _dialogs = dialogs;
            Workspace = workspace;

            HardwareItems = new ObservableCollection<HardwareOptionItem>(
                HardwareComponentCatalog.All.Select(d => new HardwareOptionItem(d, d.IsDefault)));

            MatchRequirements = new ObservableCollection<MatchRequirementOption>
            {
                new(0, "全部一致（推荐）"),
                new(2, "至少 2 项"),
                new(1, "至少 1 项"),
            };

            _selectedMatchRequirement = MatchRequirements[0];
        }

        public LicenseWorkspace Workspace { get; }

        public ObservableCollection<HardwareOptionItem> HardwareItems { get; }

        public ObservableCollection<MatchRequirementOption> MatchRequirements { get; }

        [ObservableProperty]
        private MatchRequirementOption? _selectedMatchRequirement;

        [ObservableProperty]
        private string _hardwareInfoText = string.Empty;

        public HardwareComponent SelectedComponents
            => HardwareItems
                .Where(item => item.IsSelected)
                .Aggregate(HardwareComponent.None, (current, item) => current | item.Component);

        [RelayCommand]
        private async Task GenerateSerialNoAsync()
        {
            if (IsBusy)
            {
                return;
            }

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
                    SetStatus("生成机器码失败：没有采集到有效硬件，或当前系统不支持。", InfoBarSeverity.Error);
                    return;
                }

                Workspace.SerialNo = serialNo;
                var detail = Client.GetSerialNoDetail(serialNo);
                HardwareInfoText = detail?.ToDisplayString() ?? "机器码解析失败。";
                SetStatus(
                    $"机器码已生成，参与硬件 {detail?.Components.Count ?? 0} 项。",
                    InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                SetStatus("生成机器码失败：" + ex.Message, InfoBarSeverity.Error);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task RefreshHardwareAsync()
        {
            if (IsBusy)
            {
                return;
            }

            IsBusy = true;
            SetStatus("正在读取本机硬件...", InfoBarSeverity.Informational);
            try
            {
                var all = await Task.Run(
                    () => Client.GetMachineInfo(
                        new HardwareOptions { Components = HardwareComponent.All }));

                if (all.Count == 0 || all.All(item => !item.IsAvailable))
                {
                    HardwareInfoText = "没有采集到硬件信息。";
                    SetStatus("读取硬件失败。", InfoBarSeverity.Error);
                    return;
                }

                HardwareInfoText = FormatHardwareInfo(all);
                SetStatus(
                    $"已读取 {all.Count(item => item.IsAvailable)}/{all.Count} 项硬件。",
                    InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                SetStatus("读取硬件失败：" + ex.Message, InfoBarSeverity.Error);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void OpenSerialNo()
        {
            var path = _dialogs.OpenFile("打开机器码文件", "机器码文件|*.txt;*.lic|所有文件|*.*");
            if (path == null)
            {
                return;
            }

            try
            {
                var serialNo = File.ReadAllText(path).Trim();
                Workspace.SerialNo = serialNo;

                var detail = Client.GetSerialNoDetail(serialNo);
                HardwareInfoText = detail?.ToDisplayString() ?? "无法解析机器码。";
                SetStatus(
                    detail == null
                        ? "机器码格式无法识别。"
                        : $"已加载机器码，参与硬件 {detail.Components.Count} 项。",
                    detail == null ? InfoBarSeverity.Error : InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                SetStatus("加载机器码失败：" + ex.Message, InfoBarSeverity.Error);
            }
        }

        [RelayCommand]
        private void CopySerialNo()
        {
            if (string.IsNullOrEmpty(Workspace.SerialNo))
            {
                SetStatus("没有可复制的机器码。", InfoBarSeverity.Warning);
                return;
            }

            SetStatus(
                _dialogs.TrySetClipboardText(Workspace.SerialNo)
                    ? "机器码已复制到剪贴板。"
                    : "复制失败。",
                InfoBarSeverity.Informational);
        }

        [RelayCommand]
        private void SelectRecommended()
        {
            foreach (var item in HardwareItems)
            {
                item.IsSelected = item.IsDefault;
            }

            SetStatus("已选择推荐的稳定硬件组合。", InfoBarSeverity.Informational);
        }

        [RelayCommand]
        private void SelectAll()
        {
            foreach (var item in HardwareItems)
            {
                item.IsSelected = true;
            }

            SetStatus("已选择全部硬件项。", InfoBarSeverity.Informational);
        }

        private HardwareOptions? BuildOptions()
        {
            var components = SelectedComponents;
            if (components == HardwareComponent.None)
            {
                SetStatus("请至少勾选一项参与机器码的硬件。", InfoBarSeverity.Warning);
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
}
