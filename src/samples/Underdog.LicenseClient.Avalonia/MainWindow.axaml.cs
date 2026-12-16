using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Underdog.LicenseClient;

namespace Underdog.LicenseClient.AvaloniaSample;

public partial class MainWindow : Window
{
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();
        StatusText.Text = "点击“生成机器码”开始。当前平台：" + (OperatingSystem.IsLinux() ? "Linux" : "Windows");
    }

    private async void OnGenerateClicked(object? sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            StatusText.Text = "正在读取本机硬件...";
            var serialNo = await Task.Run(() => LicenseClient.GenSerialNo());
            SerialNoBox.Text = serialNo;

            if (string.IsNullOrWhiteSpace(serialNo))
            {
                StatusText.Text = "没有采集到有效硬件。Linux 请确认 /etc/machine-id、/proc/cpuinfo 可读。";
                HardwareList.ItemsSource = Array.Empty<string>();
                UpdateActionButtons();
                return;
            }

            var info = await Task.Run(() => LicenseClient.GetMachineInfo());
            HardwareList.ItemsSource = info
                .Select(item => $"[{item.Code}] {item.DisplayName}: "
                    + (item.IsAvailable ? item.Value : "[未获取] " + item.Error))
                .ToList();

            var availableCount = info.Count(i => i.IsAvailable);
            StatusText.Text = $"机器码生成成功（采集到 {availableCount}/{info.Count} 项可用硬件），可点击“复制机器码”或“另存为文件”。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "生成失败：" + ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnCopyClicked(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SerialNoBox.Text))
        {
            StatusText.Text = "请先生成机器码。";
            return;
        }

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard == null)
            {
                StatusText.Text = "当前环境无法访问系统剪贴板，请手动全选复制。";
                return;
            }

            await clipboard.SetTextAsync(SerialNoBox.Text);
            StatusText.Text = "机器码已复制到剪贴板。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "复制失败：" + ex.Message;
        }
    }

    private async void OnSaveClicked(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SerialNoBox.Text))
        {
            StatusText.Text = "请先生成机器码。";
            return;
        }

        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "保存机器码文件",
                SuggestedFileName = "machine-code.txt",
                DefaultExtension = "txt",
                FileTypeChoices =
                [
                    new FilePickerFileType("文本文件") { Patterns = ["*.txt"] },
                ],
            });

            if (file == null)
            {
                return;
            }

            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(SerialNoBox.Text);
            StatusText.Text = "已保存到：" + (file.TryGetLocalPath() ?? file.Name);
        }
        catch (Exception ex)
        {
            StatusText.Text = "保存失败：" + ex.Message;
        }
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        GenerateButton.IsEnabled = !busy;
        UpdateActionButtons();
    }

    private void UpdateActionButtons()
    {
        var hasText = !string.IsNullOrWhiteSpace(SerialNoBox.Text);
        CopyButton.IsEnabled = !_isBusy && hasText;
        SaveButton.IsEnabled = !_isBusy && hasText;
    }
}
