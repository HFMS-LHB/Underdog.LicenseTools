using Avalonia.Controls;
using Avalonia.Interactivity;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Underdog.LicenseClient;

namespace Underdog.LicenseClient.AvaloniaSample;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        StatusText.Text = "点击“生成机器码”开始。当前平台：" + (OperatingSystem.IsLinux() ? "Linux" : "Windows");
    }

    private async void OnGenerateClicked(object? sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "正在读取硬件...";
            var serialNo = await Task.Run(() => LicenseClient.GenSerialNo());
            SerialNoBox.Text = serialNo;

            if (string.IsNullOrWhiteSpace(serialNo))
            {
                StatusText.Text = "没有采集到有效硬件。Linux 请确认 /etc/machine-id、/proc/cpuinfo 可读。";
                HardwareList.ItemsSource = Array.Empty<string>();
                return;
            }

            var info = await Task.Run(() => LicenseClient.GetMachineInfo());
            HardwareList.ItemsSource = info
                .Select(item => $"[{item.Code}] {item.DisplayName}: "
                    + (item.IsAvailable ? item.Value : "[未获取] " + item.Error))
                .ToList();

            StatusText.Text = "机器码生成成功。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "生成失败：" + ex.Message;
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
            var path = Path.Combine(Environment.CurrentDirectory, "machine-code.txt");
            await File.WriteAllTextAsync(path, SerialNoBox.Text);
            StatusText.Text = "已保存：" + path;
        }
        catch (Exception ex)
        {
            StatusText.Text = "保存失败：" + ex.Message;
        }
    }
}
