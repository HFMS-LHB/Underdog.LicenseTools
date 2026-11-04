using System;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 硬件信息读取工具。相比旧版实现，这里的每一项都做了空值处理、占位值过滤、
    /// 多实例排序和 WMI 重试，因此结果在同一台机器上是稳定的。
    /// 新代码建议直接使用 <see cref="LicenseClient.GetMachineInfo"/> 或
    /// <see cref="HardwareCollector"/> 获取结构化的硬件信息。
    /// </summary>
    public static class ComputerHelper
    {
        /// <summary>
        /// 获取默认硬件组合的规范化信息串，格式为 <c>UUID=...;SYS=...;BB=...</c>。
        /// 未采集到的项会被省略。
        /// </summary>
        public static string GetComputeInfo()
        {
            try
            {
                return new HardwareCollector()
                    .Collect(HardwareOptions.Default)
                    .ToCanonicalString();
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        /// <summary>获取 CPU 序列号（多路 CPU 排序合并）。</summary>
        public static string GetCPUInfo() => Read(HardwareComponent.Cpu);

        /// <summary>获取物理显卡 PNP 设备 ID（多显卡排序合并）。</summary>
        public static string GetGPUInfo() => Read(HardwareComponent.Gpu);

        /// <summary>获取主板序列号；占位值时改用主板厂商+型号。</summary>
        public static string GetBaseBoardInfo() => Read(HardwareComponent.BaseBoard);

        /// <summary>获取 BIOS 序列号；占位值时改用 BIOS 厂商+版本。</summary>
        public static string GetBIOSInfo() => Read(HardwareComponent.Bios);

        /// <summary>获取物理网卡 MAC（排序合并，已过滤虚拟网卡）。</summary>
        public static string GetMACInfo() => Read(HardwareComponent.Mac);

        private static string Read(HardwareComponent component)
        {
            try
            {
                return new HardwareCollector().Read(component).Value ?? string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }
    }
}
