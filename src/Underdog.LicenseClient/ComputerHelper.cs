using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading.Tasks;

namespace Underdog.LicenseClient
{
    public static class ComputerHelper
    {
        public static string GetComputeInfo()
        {
            string cpu = GetCPUInfo();
            string gpu = GetGPUInfo();
            string baseBoard = GetBaseBoardInfo();
            string bios = GetBIOSInfo();
            string mac = GetMACInfo();
            return string.Concat(cpu, gpu, baseBoard, bios, mac);
        }

        /// <summary>
        /// 获取CPU序列号
        /// </summary>
        /// <returns></returns>
        public static string GetCPUInfo()
        {
            var info = string.Empty;
            var mc = new ManagementClass("Win32_Processor");
            var moc = mc.GetInstances();
            foreach (var o in moc)
            {
                var mo = (ManagementObject)o;
                info = mo.Properties["ProcessorId"].Value.ToString();
            }
            return info;
        }

        /// <summary>
        /// 获取显卡序列号
        /// </summary>
        /// <returns></returns>
        public static string GetGPUInfo()
        {
            var info = "";
            var mos = new ManagementObjectSearcher("Select * from Win32_VideoController");
            foreach (var o in mos.Get())
            {
                var mo = (ManagementObject)o;
                info = mo["PNPDeviceID"].ToString();
            }
            return info;
        }

        /// <summary>
        /// 获取主板序列号
        /// </summary>
        /// <returns></returns>
        public static string GetBaseBoardInfo()
        {
            var info = string.Empty;
            var mos = new ManagementObjectSearcher("Select * from Win32_BaseBoard");
            foreach (var o in mos.Get())
            {
                var mo = (ManagementObject)o;
                info = mo["SerialNumber"].ToString();
            }
            return info;
        }

        /// <summary>
        /// 获取BIOS序列号
        /// </summary>
        /// <returns></returns>
        public static string GetBIOSInfo()
        {
            var info = string.Empty;
            var mos = new ManagementObjectSearcher("Select * from Win32_BIOS");
            foreach (var o in mos.Get())
            {
                var mo = (ManagementObject)o;
                info = mo["SerialNumber"].ToString();
            }
            return info;
        }


        /// <summary>
        /// 获取MAC地址
        /// </summary>
        /// <returns></returns>
        public static string GetMACInfo()
        {
            var info = string.Empty;
            var mc = new ManagementClass("Win32_NetworkAdapterConfiguration");
            var moc = mc.GetInstances();
            foreach (var o in moc)
            {
                var mo = (ManagementObject)o;
                if (!(bool)mo["IPEnabled"]) continue;
                info = mo["MacAddress"].ToString();
                break;
            }
            return info;
        }
    }
}
