using System;
using System.IO;
using System.Threading.Tasks;

using Microsoft.UI.Xaml;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace Underdog.LicenseGenerator.Maui.WinUI;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : MauiWinUIApplication
{
	/// <summary>
	/// Initializes the singleton application object.  This is the first line of authored code
	/// executed, and as such is the logical equivalent of main() or WinMain().
	/// </summary>
	public App()
	{
		this.InitializeComponent();
		this.UnhandledException += (_, e) => Log("WinUI.UnhandledException", e.Exception);
		AppDomain.CurrentDomain.UnhandledException += (_, e) =>
			Log("AppDomain.UnhandledException", e.ExceptionObject as Exception);
		TaskScheduler.UnobservedTaskException += (_, e) =>
			Log("TaskScheduler.UnobservedTaskException", e.Exception);
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

	private static void Log(string source, Exception? exception)
	{
		try
		{
			var path = Path.Combine(Path.GetTempPath(), "underdog-maui-win-error.txt");
			File.AppendAllText(
				path,
				$"[{DateTime.Now:O}] {source}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
		}
		catch
		{
			// 诊断日志写入失败时忽略，避免影响原始异常。
		}
	}
}
