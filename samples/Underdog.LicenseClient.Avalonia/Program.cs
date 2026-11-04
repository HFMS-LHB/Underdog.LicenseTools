using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

using System;
using System.IO;

namespace Underdog.LicenseClient.AvaloniaSample;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // 无界面模式，便于在 Linux CI / 服务器上验证机器码生成。
        if (args.Length >= 2 && args[0] == "--generate")
        {
            return Generate(args[1]);
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    private static int Generate(string outputPath)
    {
        var serialNo = Underdog.LicenseClient.LicenseClient.GenSerialNo();
        if (string.IsNullOrWhiteSpace(serialNo))
        {
            Console.Error.WriteLine("没有采集到有效硬件，无法生成机器码。");
            return 1;
        }

        var fullPath = Path.GetFullPath(outputPath);
        File.WriteAllText(fullPath, serialNo);
        Console.WriteLine("machine-code.txt: " + fullPath);
        Console.WriteLine(serialNo);
        Console.WriteLine();

        var detail = Underdog.LicenseClient.LicenseClient.GetSerialNoDetail(serialNo);
        Console.WriteLine(detail?.ToDisplayString() ?? "机器码解析失败。");
        return 0;
    }
}
