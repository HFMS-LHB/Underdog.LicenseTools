using System.Windows.Controls;

using Underdog.LicenseGenerator.Helpers;

namespace Underdog.LicenseGenerator.Views.Pages
{
    /// <summary>
    /// Interaction logic for AboutPage.xaml
    /// </summary>
    public partial class AboutPage : Page
    {
        public AboutPage()
        {
            InitializeComponent();
            PageScrollHelper.ConstrainToAncestorFrame(this, ContentScrollViewer);
        }
    }
}
