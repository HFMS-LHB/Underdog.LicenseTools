using System.Windows.Controls;

using Underdog.LicenseGenerator.Helpers;

namespace Underdog.LicenseGenerator.Views.Pages
{
    /// <summary>
    /// Interaction logic for MachineCodePage.xaml
    /// </summary>
    public partial class MachineCodePage : Page
    {
        public MachineCodePage()
        {
            InitializeComponent();
            PageScrollHelper.ConstrainToAncestorFrame(this, ContentScrollViewer);
        }
    }
}
