using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Threading;

using Microsoft.Win32;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 硬件值提供者。默认实现使用 WMI/注册表，测试时可以替换为固定值。
    /// </summary>
    internal interface IHardwareValueProvider
    {
        HardwareComponentValue Read(HardwareComponent component);
    }

    /// <summary>
    /// 硬件采集器。每一项独立采集，单项失败不会影响其他项。
    /// </summary>
    public sealed class HardwareCollector
    {
        private readonly IHardwareValueProvider? _provider;
        private readonly string? _hostRootPath;

        /// <summary>使用系统默认的 WMI/Linux 硬件实现。</summary>
        public HardwareCollector(string? hostRootPath = null)
        {
            _hostRootPath = hostRootPath;
        }

        internal HardwareCollector(IHardwareValueProvider provider)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        }

        private IHardwareValueProvider ResolveProvider(string? overrideHostRoot)
        {
            if (_provider != null)
            {
                return _provider;
            }

            if (OperatingSystem.IsWindows())
            {
                return WmiHardwareProvider.Instance;
            }

            if (OperatingSystem.IsLinux())
            {
                return LinuxHardwareProvider.CreateForRoot(overrideHostRoot ?? _hostRootPath);
            }

            return UnsupportedHardwareProvider.Instance;
        }

        /// <summary>按选项采集硬件信息，返回顺序固定。</summary>
        public IReadOnlyList<HardwareComponentValue> Collect(HardwareOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            var components = options.Components;
            if (components == HardwareComponent.None)
            {
                throw new ArgumentException("至少需要选择一项硬件。", nameof(options));
            }

            var provider = ResolveProvider(options.HostRootPath);
            var values = new List<HardwareComponentValue>();
            foreach (var descriptor in HardwareComponentCatalog.Enumerate(components))
            {
                values.Add(ReadSafe(provider, descriptor.Component));
            }

            return values;
        }

        /// <summary>采集单个硬件项。</summary>
        public HardwareComponentValue Read(HardwareComponent component)
            => ReadSafe(ResolveProvider(null), component);

        private static HardwareComponentValue ReadSafe(IHardwareValueProvider provider, HardwareComponent component)
        {
            try
            {
                return provider.Read(component);
            }
            catch (PlatformNotSupportedException)
            {
                return HardwareComponentValue.Unavailable(component, "当前平台不支持硬件采集（仅支持 Windows / Linux）。");
            }
            catch (Exception ex)
            {
                return HardwareComponentValue.Unavailable(component, ex.Message);
            }
        }
    }

    internal sealed class UnsupportedHardwareProvider : IHardwareValueProvider
    {
        public static UnsupportedHardwareProvider Instance { get; } = new();

        public HardwareComponentValue Read(HardwareComponent component)
            => HardwareComponentValue.Unavailable(component, "当前平台不支持硬件采集（仅支持 Windows）。");
    }

    /// <summary>
    /// 使用 WMI、注册表和 Win32 API 读取硬件信息。
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal sealed class WmiHardwareProvider : IHardwareValueProvider
    {
        public static WmiHardwareProvider Instance { get; } = new();

        public HardwareComponentValue Read(HardwareComponent component)
        {
            if (!OperatingSystem.IsWindows())
            {
                return HardwareComponentValue.Unavailable(component, "当前平台不支持硬件采集（仅支持 Windows）。");
            }

            try
            {
                return component switch
                {
                    HardwareComponent.SystemUuid => ReadSystemUuid(),
                    HardwareComponent.SystemSerial => ReadSystemSerial(),
                    HardwareComponent.BaseBoard => ReadBaseBoard(),
                    HardwareComponent.Bios => ReadBios(),
                    HardwareComponent.Cpu => ReadCpu(),
                    HardwareComponent.MachineGuid => ReadMachineGuid(),
                    HardwareComponent.SystemVolume => ReadSystemVolume(),
                    HardwareComponent.Disk => ReadDisk(),
                    HardwareComponent.Mac => ReadMac(),
                    HardwareComponent.Gpu => ReadGpu(),
                    HardwareComponent.WindowsProductId => ReadWindowsProductId(),
                    _ => HardwareComponentValue.Unavailable(component, "未知的硬件项。"),
                };
            }
            catch (Exception ex)
            {
                return HardwareComponentValue.Unavailable(component, ex.Message);
            }
        }

        private static HardwareComponentValue ReadSystemUuid()
        {
            const HardwareComponent component = HardwareComponent.SystemUuid;
            var rows = WmiQuery.Query("SELECT UUID FROM Win32_ComputerSystemProduct", "UUID");
            var values = rows
                .Select(r => HardwareValueNormalizer.NormalizeUuid(r.GetValueOrDefault("UUID")))
                .Where(v => v != null)
                .Select(v => v!)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToList();

            return values.Count == 0
                ? HardwareComponentValue.Unavailable(component, "未读取到有效的 SMBIOS UUID。")
                : HardwareComponentValue.Available(component, string.Join("+", values));
        }

        private static HardwareComponentValue ReadSystemSerial()
        {
            const HardwareComponent component = HardwareComponent.SystemSerial;
            var rows = WmiQuery.Query(
                "SELECT IdentifyingNumber FROM Win32_ComputerSystemProduct",
                "IdentifyingNumber");

            var values = rows
                .Select(r => HardwareValueNormalizer.Normalize(r.GetValueOrDefault("IdentifyingNumber")))
                .Where(v => v != null)
                .Select(v => v!)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToList();

            return values.Count == 0
                ? HardwareComponentValue.Unavailable(component, "未读取到有效的整机序列号。")
                : HardwareComponentValue.Available(component, string.Join("+", values));
        }

        private static HardwareComponentValue ReadBaseBoard()
        {
            const HardwareComponent component = HardwareComponent.BaseBoard;
            var rows = WmiQuery.Query(
                "SELECT SerialNumber, Manufacturer, Product FROM Win32_BaseBoard",
                "SerialNumber", "Manufacturer", "Product");

            var values = new List<string>();
            foreach (var row in rows)
            {
                var serial = HardwareValueNormalizer.Normalize(row.GetValueOrDefault("SerialNumber"));
                if (serial != null)
                {
                    values.Add(serial);
                    continue;
                }

                // 序列号为占位值时，用厂商+型号作为稳定替代。
                var fallback = HardwareValueNormalizer.Combine(
                    HardwareValueNormalizer.Normalize(row.GetValueOrDefault("Manufacturer")),
                    HardwareValueNormalizer.Normalize(row.GetValueOrDefault("Product")));
                if (fallback != null)
                {
                    values.Add(fallback);
                }
            }

            return ToValue(component, values, "未读取到有效的主板序列号或型号。");
        }

        private static HardwareComponentValue ReadBios()
        {
            const HardwareComponent component = HardwareComponent.Bios;
            var rows = WmiQuery.Query(
                "SELECT SerialNumber, Manufacturer, SMBIOSBIOSVersion FROM Win32_BIOS",
                "SerialNumber", "Manufacturer", "SMBIOSBIOSVersion");

            var values = new List<string>();
            foreach (var row in rows)
            {
                var serial = HardwareValueNormalizer.Normalize(row.GetValueOrDefault("SerialNumber"));
                if (serial != null)
                {
                    values.Add(serial);
                    continue;
                }

                var fallback = HardwareValueNormalizer.Combine(
                    HardwareValueNormalizer.Normalize(row.GetValueOrDefault("Manufacturer")),
                    HardwareValueNormalizer.Normalize(row.GetValueOrDefault("SMBIOSBIOSVersion")));
                if (fallback != null)
                {
                    values.Add(fallback);
                }
            }

            return ToValue(component, values, "未读取到有效的 BIOS 序列号或版本。");
        }

        private static HardwareComponentValue ReadCpu()
        {
            const HardwareComponent component = HardwareComponent.Cpu;
            var rows = WmiQuery.Query(
                "SELECT ProcessorId, Manufacturer, Name FROM Win32_Processor",
                "ProcessorId", "Manufacturer", "Name");

            // ProcessorId 通常稳定；多路 CPU 时排序合并，避免 WMI 枚举顺序影响结果。
            var ids = rows
                .Select(r => HardwareValueNormalizer.Normalize(r.GetValueOrDefault("ProcessorId")))
                .Where(v => v != null)
                .Select(v => v!)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToList();

            if (ids.Count > 0)
            {
                return HardwareComponentValue.Available(component, string.Join("+", ids));
            }

            // 部分 CPU/虚拟机取不到 ProcessorId，退回厂商+型号。
            var names = rows
                .Select(r => HardwareValueNormalizer.Combine(
                    HardwareValueNormalizer.Normalize(r.GetValueOrDefault("Manufacturer")),
                    HardwareValueNormalizer.Normalize(r.GetValueOrDefault("Name"))))
                .Where(v => v != null)
                .Select(v => v!)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToList();

            return names.Count == 0
                ? HardwareComponentValue.Unavailable(component, "未读取到有效的 CPU 序列号。")
                : HardwareComponentValue.Available(component, string.Join("+", names));
        }

        private static HardwareComponentValue ReadMachineGuid()
        {
            const HardwareComponent component = HardwareComponent.MachineGuid;
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                    if (key?.GetValue("MachineGuid") is string value)
                    {
                        var normalized = HardwareValueNormalizer.NormalizeUuid(value)
                            ?? HardwareValueNormalizer.Normalize(value);
                        if (normalized != null)
                        {
                            return HardwareComponentValue.Available(component, normalized);
                        }
                    }
                }
                catch (Exception)
                {
                    // 换一个注册表视图再试。
                }
            }

            return HardwareComponentValue.Unavailable(component, "未读取到 MachineGuid。");
        }

        private static HardwareComponentValue ReadSystemVolume()
        {
            const HardwareComponent component = HardwareComponent.SystemVolume;
            var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var root = Path.GetPathRoot(windowsDirectory);
            if (string.IsNullOrEmpty(root))
            {
                return HardwareComponentValue.Unavailable(component, "无法确定系统盘路径。");
            }

            if (!GetVolumeInformation(root, null, 0, out var serial, out _, out _, null, 0))
            {
                return HardwareComponentValue.Unavailable(
                    component,
                    $"读取系统盘卷序列号失败（Win32 错误 {Marshal.GetLastWin32Error()}）。");
            }

            var normalized = HardwareValueNormalizer.NormalizeVolumeSerial(serial.ToString("X8", CultureInfo.InvariantCulture));
            return normalized == null
                ? HardwareComponentValue.Unavailable(component, "系统盘卷序列号无效。")
                : HardwareComponentValue.Available(component, normalized);
        }

        private static HardwareComponentValue ReadDisk()
        {
            const HardwareComponent component = HardwareComponent.Disk;
            var systemDrive = GetSystemDrive();
            if (systemDrive == null)
            {
                return HardwareComponentValue.Unavailable(component, "无法确定系统盘盘符。");
            }

            var partitions = WmiQuery.Query(
                $"ASSOCIATORS OF {{Win32_LogicalDisk.DeviceID=\"{EscapeWql(systemDrive)}\"}} "
                + "WHERE AssocClass=Win32_LogicalDiskToPartition",
                "DeviceID", "DiskIndex");

            foreach (var partition in partitions)
            {
                var diskIndexText = partition.GetValueOrDefault("DiskIndex");
                if (!int.TryParse(diskIndexText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var diskIndex))
                {
                    // 某些系统不返回 DiskIndex，从 "Disk #0, Partition #2" 中解析。
                    var deviceId = partition.GetValueOrDefault("DeviceID");
                    if (deviceId != null)
                    {
                        var match = Regex.Match(deviceId, @"Disk\s*#\s*(\d+)", RegexOptions.IgnoreCase);
                        if (match.Success)
                        {
                            diskIndex = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                        }
                        else
                        {
                            continue;
                        }
                    }
                    else
                    {
                        continue;
                    }
                }

                var drives = WmiQuery.Query(
                    $"SELECT SerialNumber, PNPDeviceID, Model FROM Win32_DiskDrive "
                    + $"WHERE Index = {diskIndex.ToString(CultureInfo.InvariantCulture)}",
                    "SerialNumber", "PNPDeviceID", "Model");

                foreach (var drive in drives)
                {
                    var serial = HardwareValueNormalizer.Normalize(drive.GetValueOrDefault("SerialNumber"));
                    if (serial != null)
                    {
                        return HardwareComponentValue.Available(component, serial);
                    }

                    // 部分 NVMe/USB 硬盘不返回序列号，PNPDeviceID 也是稳定的。
                    var pnp = HardwareValueNormalizer.Normalize(drive.GetValueOrDefault("PNPDeviceID"));
                    if (pnp != null)
                    {
                        return HardwareComponentValue.Available(component, pnp);
                    }

                    var model = HardwareValueNormalizer.Normalize(drive.GetValueOrDefault("Model"));
                    if (model != null)
                    {
                        return HardwareComponentValue.Available(component, model);
                    }
                }
            }

            return HardwareComponentValue.Unavailable(component, "未能定位系统盘所在的物理硬盘。");
        }

        private static HardwareComponentValue ReadMac()
        {
            const HardwareComponent component = HardwareComponent.Mac;
            var rows = WmiQuery.Query(
                "SELECT MACAddress, PNPDeviceID, AdapterType, Name, Manufacturer, PhysicalAdapter "
                + "FROM Win32_NetworkAdapter",
                "MACAddress", "PNPDeviceID", "AdapterType", "Name", "Manufacturer", "PhysicalAdapter");

            var values = new List<string>();
            foreach (var row in rows)
            {
                var physical = row.GetValueOrDefault("PhysicalAdapter");
                if (bool.TryParse(physical, out var isPhysical) && !isPhysical)
                {
                    continue;
                }

                if (IsVirtualNetworkAdapter(
                        row.GetValueOrDefault("PNPDeviceID"),
                        row.GetValueOrDefault("Name"),
                        row.GetValueOrDefault("Manufacturer"),
                        row.GetValueOrDefault("AdapterType")))
                {
                    continue;
                }

                var mac = HardwareValueNormalizer.NormalizeMac(row.GetValueOrDefault("MACAddress"));
                if (mac != null)
                {
                    values.Add(mac);
                }
            }

            return ToValue(component, values, "未读取到有效的物理网卡 MAC。");
        }

        private static HardwareComponentValue ReadGpu()
        {
            const HardwareComponent component = HardwareComponent.Gpu;
            var rows = WmiQuery.Query(
                "SELECT PNPDeviceID, Name FROM Win32_VideoController",
                "PNPDeviceID", "Name");

            var values = new List<string>();
            foreach (var row in rows)
            {
                var pnp = HardwareValueNormalizer.Normalize(row.GetValueOrDefault("PNPDeviceID"));
                if (pnp == null || IsVirtualGpu(pnp, row.GetValueOrDefault("Name")))
                {
                    continue;
                }

                values.Add(pnp);
            }

            return ToValue(component, values, "未读取到有效的物理显卡。");
        }

        private static HardwareComponentValue ReadWindowsProductId()
        {
            const HardwareComponent component = HardwareComponent.WindowsProductId;

            // 某些 Windows 版本的 WMI 提供程序会把 SELECT ProductId, SerialNumber 判定为无效查询，
            // 因此这里用 SELECT * 再按属性名取值。
            var rows = WmiQuery.Query(
                "SELECT * FROM Win32_OperatingSystem",
                "ProductId", "SerialNumber");

            var values = new List<string>();
            foreach (var row in rows)
            {
                var value = HardwareValueNormalizer.Normalize(row.GetValueOrDefault("ProductId"))
                    ?? HardwareValueNormalizer.Normalize(row.GetValueOrDefault("SerialNumber"));
                if (value != null)
                {
                    values.Add(value);
                }
            }

            return ToValue(component, values, "未读取到 Windows 产品 ID。");
        }

        private static HardwareComponentValue ToValue(
            HardwareComponent component,
            IEnumerable<string> values,
            string unavailableMessage)
        {
            var distinct = values
                .Distinct(StringComparer.Ordinal)
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToList();

            return distinct.Count == 0
                ? HardwareComponentValue.Unavailable(component, unavailableMessage)
                : HardwareComponentValue.Available(component, string.Join("+", distinct));
        }

        private static bool IsVirtualNetworkAdapter(
            string? pnpDeviceId,
            string? name,
            string? manufacturer,
            string? adapterType)
        {
            var pnp = pnpDeviceId?.ToUpperInvariant() ?? string.Empty;
            var adapterName = name?.ToUpperInvariant() ?? string.Empty;
            var adapterManufacturer = manufacturer?.ToUpperInvariant() ?? string.Empty;
            var type = adapterType?.ToUpperInvariant() ?? string.Empty;

            if (pnp.StartsWith("ROOT\\", StringComparison.Ordinal)
                || pnp.StartsWith("SWD\\", StringComparison.Ordinal)
                || pnp.StartsWith("BTH\\", StringComparison.Ordinal)
                || pnp.StartsWith("VMBUS\\", StringComparison.Ordinal))
            {
                return true;
            }

            if (type.Contains("TUNNEL", StringComparison.Ordinal)
                || type.Contains("LOOPBACK", StringComparison.Ordinal))
            {
                return true;
            }

            if (ContainsAny(
                    adapterName,
                    "VIRTUAL",
                    "VMWARE",
                    "VIRTUALBOX",
                    "HYPER-V",
                    "WI-FI DIRECT",
                    "TEREDO",
                    "ISATAP",
                    "KERNEL DEBUG",
                    "LOOPBACK",
                    "TAP-WINDOWS",
                    "WIREGUARD",
                    "OPENVPN",
                    "VPN",
                    "BLUETOOTH",
                    "WAN MINIPORT",
                    "NPCAP"))
            {
                return true;
            }

            return ContainsAny(
                adapterManufacturer,
                "VMWARE",
                "VIRTUALBOX",
                "HYPER-V",
                "CITRIX",
                "PARALLELS",
                "TAP-WINDOWS");
        }

        private static bool IsVirtualGpu(string pnpDeviceId, string? name)
        {
            var pnp = pnpDeviceId.ToUpperInvariant();
            if (pnp.StartsWith("ROOT\\", StringComparison.Ordinal)
                || pnp.StartsWith("SWD\\", StringComparison.Ordinal))
            {
                return true;
            }

            var gpuName = name?.ToUpperInvariant() ?? string.Empty;
            return ContainsAny(
                gpuName,
                "MICROSOFT BASIC DISPLAY",
                "MICROSOFT REMOTE DISPLAY",
                "REMOTE DISPLAY",
                "VMWARE",
                "VIRTUALBOX",
                "HYPER-V",
                "CITRIX",
                "PARALLELS",
                "VIRTUAL");
        }

        private static bool ContainsAny(string value, params string[] keywords)
            => keywords.Any(keyword => value.Contains(keyword, StringComparison.Ordinal));

        private static string? GetSystemDrive()
        {
            var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var root = Path.GetPathRoot(windowsDirectory);
            return string.IsNullOrEmpty(root) ? null : root.TrimEnd('\\');
        }

        private static string EscapeWql(string value)
            => value.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\"", "\\\"", StringComparison.Ordinal);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumeInformationW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVolumeInformation(
            string lpRootPathName,
            System.Text.StringBuilder? lpVolumeNameBuffer,
            int nVolumeNameSize,
            out uint lpVolumeSerialNumber,
            out uint lpMaximumComponentLength,
            out uint lpFileSystemFlags,
            System.Text.StringBuilder? lpFileSystemNameBuffer,
            int nFileSystemNameSize);
    }

    /// <summary>
    /// 带重试的 WMI 查询。WMI 服务在开机早期可能短暂不可用，重试可以避免偶发失败。
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static class WmiQuery
    {
        private const int MaxAttempts = 3;

        public static IReadOnlyList<IReadOnlyDictionary<string, string?>> Query(
            string wql,
            params string[] properties)
        {
            var rows = new List<IReadOnlyDictionary<string, string?>>();

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var searcher = new ManagementObjectSearcher(wql);
                    using var collection = searcher.Get();
                    foreach (ManagementObject item in collection)
                    {
                        using (item)
                        {
                            var row = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                            foreach (var property in properties)
                            {
                                string? value = null;
                                try
                                {
                                    value = item[property]?.ToString();
                                }
                                catch (ManagementException)
                                {
                                    // 属性不存在时忽略。
                                }

                                row[property] = value;
                            }

                            rows.Add(row);
                        }
                    }

                    return rows;
                }
                catch (Exception ex) when (IsTransient(ex) && attempt < MaxAttempts)
                {
                    Thread.Sleep(100 * attempt);
                }
            }
        }

        private static bool IsTransient(Exception exception)
            => exception is ManagementException
                or System.Runtime.InteropServices.COMException
                or UnauthorizedAccessException
                or InvalidOperationException;
    }
}
