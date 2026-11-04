using System.Management;
using System.Runtime.Versioning;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// v1 旧机器码的硬件拼接逻辑。行为与原 ComputerHelper 保持一致，
    /// 仅用于校验已经签发出去的旧授权，不要在新代码中使用。
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static class LegacyComputerHelper
    {
        public static string GetComputeInfo()
        {
            return string.Concat(
                GetCPUInfo(),
                GetGPUInfo(),
                GetBaseBoardInfo(),
                GetBIOSInfo(),
                GetMACInfo());
        }

        private static string GetCPUInfo()
        {
            var info = string.Empty;
            using var mc = new ManagementClass("Win32_Processor");
            using var moc = mc.GetInstances();
            foreach (ManagementObject mo in moc)
            {
                using (mo)
                {
                    // 旧实现取最后一个实例；这里保持同样的枚举行为。
                    info = mo.Properties["ProcessorId"].Value?.ToString() ?? string.Empty;
                }
            }

            return info;
        }

        private static string GetGPUInfo()
        {
            var info = string.Empty;
            using var searcher = new ManagementObjectSearcher("Select * from Win32_VideoController");
            using var moc = searcher.Get();
            foreach (ManagementObject mo in moc)
            {
                using (mo)
                {
                    info = mo["PNPDeviceID"]?.ToString() ?? string.Empty;
                }
            }

            return info;
        }

        private static string GetBaseBoardInfo()
        {
            var info = string.Empty;
            using var searcher = new ManagementObjectSearcher("Select * from Win32_BaseBoard");
            using var moc = searcher.Get();
            foreach (ManagementObject mo in moc)
            {
                using (mo)
                {
                    info = mo["SerialNumber"]?.ToString() ?? string.Empty;
                }
            }

            return info;
        }

        private static string GetBIOSInfo()
        {
            var info = string.Empty;
            using var searcher = new ManagementObjectSearcher("Select * from Win32_BIOS");
            using var moc = searcher.Get();
            foreach (ManagementObject mo in moc)
            {
                using (mo)
                {
                    info = mo["SerialNumber"]?.ToString() ?? string.Empty;
                }
            }

            return info;
        }

        private static string GetMACInfo()
        {
            var info = string.Empty;
            using var mc = new ManagementClass("Win32_NetworkAdapterConfiguration");
            using var moc = mc.GetInstances();
            foreach (ManagementObject mo in moc)
            {
                using (mo)
                {
                    // 旧实现取第一个 IPEnabled 的网卡；这里保持同样的枚举行为。
                    var ipEnabled = mo["IPEnabled"] as bool? ?? false;
                    if (!ipEnabled)
                    {
                        continue;
                    }

                    info = mo["MacAddress"]?.ToString() ?? string.Empty;
                    break;
                }
            }

            return info;
        }
    }
}
