using System.Windows.Controls;

using Underdog.LicenseGenerator.Helpers;

namespace Underdog.LicenseGenerator.Views.Pages
{
    /// <summary>
    /// Interaction logic for LicensePage.xaml
    /// </summary>
    public partial class LicensePage : Page
    {
        public LicensePage()
        {
            InitializeComponent();
            PageScrollHelper.ConstrainToAncestorFrame(this, ContentScrollViewer);
        }
    }
}
