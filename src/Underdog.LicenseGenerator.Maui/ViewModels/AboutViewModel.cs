using System.Runtime.InteropServices;

using Microsoft.Maui.ApplicationModel;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed class AboutViewModel
{
    public string VersionText => "v" + AppInfo.Current.VersionString;

    public string BuildText => "Build " + AppInfo.Current.BuildString;

    public string RuntimeText => RuntimeInformation.FrameworkDescription;
}
