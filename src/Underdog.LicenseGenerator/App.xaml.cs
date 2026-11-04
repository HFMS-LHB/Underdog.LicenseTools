using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;

using Underdog.LicenseGenerator.Services;
using Underdog.LicenseGenerator.ViewModels;
using Underdog.LicenseGenerator.Views;

namespace Underdog.LicenseGenerator
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private static readonly string CrashLogPath = Path.Combine(
            Path.GetTempPath(),
            "Underdog.LicenseGenerator.error.log");

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            try
            {
                var dialogs = new DialogService();
                var workspace = new LicenseWorkspace();
                var shell = new ShellViewModel(dialogs, workspace);
                var window = new MainWindow(shell);

                MainWindow = window;
                window.Show();
            }
            catch (Exception ex)
            {
                WriteCrashLog(ex);
                MessageBox.Show(
                    ex.Message,
                    "启动失败",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        private void OnDispatcherUnhandledException(
            object sender,
            DispatcherUnhandledExceptionEventArgs e)
        {
            WriteCrashLog(e.Exception);
            MessageBox.Show(
                e.Exception.Message,
                "未处理的异常",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            e.Handled = true;
        }

        private static void WriteCrashLog(Exception exception)
        {
            try
            {
                File.WriteAllText(CrashLogPath, exception.ToString());
            }
            catch (Exception)
            {
                // 忽略日志写入失败。
            }
        }
    }
}
