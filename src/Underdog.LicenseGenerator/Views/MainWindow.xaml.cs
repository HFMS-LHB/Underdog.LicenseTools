using System;
using System.Windows;

using Underdog.LicenseGenerator.Services;
using Underdog.LicenseGenerator.ViewModels;
using Underdog.LicenseGenerator.Views.Pages;

using Wpf.Ui.Controls;

namespace Underdog.LicenseGenerator.Views
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : FluentWindow
    {
        public MainWindow(ShellViewModel viewModel)
        {
            ViewModel = viewModel;
            DataContext = viewModel;

            InitializeComponent();

            RootNavigation.SetPageProviderService(new AppPageProvider(viewModel));
            Loaded += OnLoaded;
        }

        public ShellViewModel ViewModel { get; }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            RootNavigation.Navigate(typeof(MachineCodePage));
        }
    }
}
