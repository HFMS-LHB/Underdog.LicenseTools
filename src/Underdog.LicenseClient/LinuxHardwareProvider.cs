using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// Linux 硬件值提供者。数据来自 /proc、/sys、/etc，不依赖 WMI、注册表或 Win32 API。
    /// 构造时可传入一个根目录，便于在任意平台用伪文件系统做单元测试。
    /// </summary>
    internal sealed class LinuxHardwareProvider : IHardwareValueProvider
    {
        private static readonly Regex NvmeRegex = new(@"^(nvme\d+n\d+)(?:p\d+)?$", RegexOptions.Compiled);
        private static readonly Regex MmcRegex = new(@"^(mmcblk\d+)(?:p\d+)?$", RegexOptions.Compiled);
        private static readonly Regex SdRegex = new(@"^((?:sd|vd|hd)[a-z]+)\d+$", RegexOptions.Compiled);
        private static readonly Regex CardRegex = new(@"^card\d+$", RegexOptions.Compiled);

        private readonly string _root;

        public static LinuxHardwareProvider Instance { get; } = new(ResolveRootPath(null));

        internal static string ResolveRootPath(string? hostRootPath)
        {
            if (!string.IsNullOrWhiteSpace(hostRootPath))
            {
                return hostRootPath.Trim();
            }

            var fromEnv = Environment.GetEnvironmentVariable(HardwareOptions.HostRootEnvVar);
            return string.IsNullOrWhiteSpace(fromEnv) ? "/" : fromEnv.Trim();
        }

        internal static LinuxHardwareProvider CreateForRoot(string? hostRootPath)
        {
            var resolved = ResolveRootPath(hostRootPath);
            return string.Equals(resolved, "/", StringComparison.Ordinal)
                ? Instance
                : new LinuxHardwareProvider(resolved);
        }

        internal LinuxHardwareProvider(string root)
        {
            _root = string.IsNullOrWhiteSpace(root) ? "/" : root;
        }

        public HardwareComponentValue Read(HardwareComponent component)
        {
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
                    HardwareComponent.WindowsProductId => ReadOsProductId(),
                    _ => HardwareComponentValue.Unavailable(component, "未知的硬件项。"),
                };
            }
            catch (Exception ex)
            {
                return HardwareComponentValue.Unavailable(component, ex.Message);
            }
        }

        private HardwareComponentValue ReadSystemUuid()
        {
            const HardwareComponent component = HardwareComponent.SystemUuid;
            var value = NormalizeUuid(ReadLine("sys/class/dmi/id/product_uuid"));

            return value == null
                ? HardwareComponentValue.Unavailable(component, "未读取到 DMI product_uuid（可能需要 root 权限）。")
                : HardwareComponentValue.Available(component, value);
        }

        private HardwareComponentValue ReadSystemSerial()
        {
            const HardwareComponent component = HardwareComponent.SystemSerial;
            var value = Normalize(ReadLine("sys/class/dmi/id/product_serial"));
            if (value != null)
            {
                return HardwareComponentValue.Available(component, value);
            }

            var fallback = HardwareValueNormalizer.Combine(
                Normalize(ReadLine("sys/class/dmi/id/sys_vendor")),
                Normalize(ReadLine("sys/class/dmi/id/product_name")));
            return fallback == null
                ? HardwareComponentValue.Unavailable(component, "未读取到整机序列号（可能需要 root 权限）。")
                : HardwareComponentValue.Available(component, fallback);
        }

        private HardwareComponentValue ReadBaseBoard()
        {
            const HardwareComponent component = HardwareComponent.BaseBoard;
            var value = Normalize(ReadLine("sys/class/dmi/id/board_serial"));
            if (value != null)
            {
                return HardwareComponentValue.Available(component, value);
            }

            var fallback = HardwareValueNormalizer.Combine(
                Normalize(ReadLine("sys/class/dmi/id/board_vendor")),
                Normalize(ReadLine("sys/class/dmi/id/board_name")));
            return fallback == null
                ? HardwareComponentValue.Unavailable(component, "未读取到主板序列号或型号。")
                : HardwareComponentValue.Available(component, fallback);
        }

        private HardwareComponentValue ReadBios()
        {
            const HardwareComponent component = HardwareComponent.Bios;
            var version = Normalize(ReadLine("sys/class/dmi/id/bios_version"));
            if (version == null)
            {
                return HardwareComponentValue.Unavailable(component, "未读取到 BIOS 版本。");
            }

            var value = HardwareValueNormalizer.Combine(
                Normalize(ReadLine("sys/class/dmi/id/bios_vendor")),
                version);
            return value == null
                ? HardwareComponentValue.Unavailable(component, "未读取到 BIOS 信息。")
                : HardwareComponentValue.Available(component, value);
        }

        private HardwareComponentValue ReadCpu()
        {
            const HardwareComponent component = HardwareComponent.Cpu;
            var text = ReadText("proc/cpuinfo");
            if (string.IsNullOrWhiteSpace(text))
            {
                return HardwareComponentValue.Unavailable(component, "未读取到 /proc/cpuinfo。");
            }

            var serials = new List<string>();
            var signatures = new List<string>();

            foreach (var block in Regex.Split(text, @"(?:\r?\n){2,}"))
            {
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var rawLine in block.Split('\n'))
                {
                    var line = rawLine.Trim();
                    var separator = line.IndexOf(':');
                    if (separator <= 0)
                    {
                        continue;
                    }

                    var key = line[..separator].Trim();
                    var value = line[(separator + 1)..].Trim();
                    if (key.Length > 0 && value.Length > 0)
                    {
                        values[key] = value;
                    }
                }

                if (values.TryGetValue("Serial", out var serial))
                {
                    var normalizedSerial = Normalize(serial);
                    if (normalizedSerial != null)
                    {
                        serials.Add(normalizedSerial);
                    }
                }

                var signatureParts = new[]
                {
                    values.GetValueOrDefault("vendor_id"),
                    values.GetValueOrDefault("model name"),
                    values.GetValueOrDefault("cpu family"),
                    values.GetValueOrDefault("model"),
                    values.GetValueOrDefault("stepping"),
                    values.GetValueOrDefault("CPU implementer"),
                    values.GetValueOrDefault("CPU part"),
                    values.GetValueOrDefault("CPU revision"),
                }.Where(part => !string.IsNullOrWhiteSpace(part));

                var signature = Normalize(string.Join("|", signatureParts));
                if (signature != null)
                {
                    signatures.Add(signature);
                }
            }

            var selected = serials.Count > 0 ? serials : signatures;
            var distinct = selected
                .Distinct(StringComparer.Ordinal)
                .OrderBy(item => item, StringComparer.Ordinal)
                .ToList();

            return distinct.Count == 0
                ? HardwareComponentValue.Unavailable(component, "未从 /proc/cpuinfo 解析出稳定的 CPU 标识。")
                : HardwareComponentValue.Available(component, string.Join("+", distinct));
        }

        private HardwareComponentValue ReadMachineGuid()
        {
            const HardwareComponent component = HardwareComponent.MachineGuid;
            var value = Normalize(ReadLine("etc/machine-id"))
                ?? Normalize(ReadLine("var/lib/dbus/machine-id"));

            return value == null
                ? HardwareComponentValue.Unavailable(component, "未读取到 /etc/machine-id。")
                : HardwareComponentValue.Available(component, value);
        }

        private HardwareComponentValue ReadSystemVolume()
        {
            const HardwareComponent component = HardwareComponent.SystemVolume;
            var device = FindRootDevice();
            if (device == null)
            {
                return HardwareComponentValue.Unavailable(component, "无法确定根文件系统设备。");
            }

            var uuid = FindRootVolumeUuid(device);
            return uuid == null
                ? HardwareComponentValue.Unavailable(component, "未找到根文件系统 UUID。")
                : HardwareComponentValue.Available(component, uuid);
        }

        private HardwareComponentValue ReadDisk()
        {
            const HardwareComponent component = HardwareComponent.Disk;
            var device = FindRootDevice();
            var candidates = new List<string>();
            if (device != null && !IsContainerOverlayDevice(device))
            {
                candidates.AddRange(ResolveBlockDeviceNames(device));
            }

            // 容器只读挂载宿主机 /sys/block 时（如 UNDERDOG_HOST_ROOT=/host），根挂载点往往是 overlay，
            // 此时自动回退扫描宿主机物理块设备（按名称排序保持稳定）。
            if (candidates.Count == 0)
            {
                candidates.AddRange(EnumeratePhysicalBlockDevices());
            }

            foreach (var name in candidates)
            {
                foreach (var relative in new[]
                {
                    $"sys/block/{name}/serial",
                    $"sys/block/{name}/device/serial",
                    $"sys/block/{name}/wwid",
                    $"sys/block/{name}/device/wwid",
                    $"sys/block/{name}/model",
                })
                {
                    var value = Normalize(ReadLine(relative));
                    if (value != null)
                    {
                        return HardwareComponentValue.Available(component, value);
                    }
                }
            }

            return HardwareComponentValue.Unavailable(component, "未读取到根磁盘序列号。");
        }

        private static bool IsContainerOverlayDevice(string device)
            => device.Equals("overlay", StringComparison.OrdinalIgnoreCase)
                || device.Equals("overlayfs", StringComparison.OrdinalIgnoreCase)
                || device.Equals("tmpfs", StringComparison.OrdinalIgnoreCase)
                || device.Equals("none", StringComparison.OrdinalIgnoreCase);

        private IReadOnlyList<string> EnumeratePhysicalBlockDevices()
        {
            var blockRoot = PathOf("sys/block");
            if (!Directory.Exists(blockRoot))
            {
                return Array.Empty<string>();
            }

            return Directory.GetDirectories(blockRoot)
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrEmpty(name) && !IsVirtualBlockDevice(name!))
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();
        }

        private static bool IsVirtualBlockDevice(string name)
        {
            var lower = name.ToLowerInvariant();
            return lower.StartsWith("loop", StringComparison.Ordinal)
                || lower.StartsWith("ram", StringComparison.Ordinal)
                || lower.StartsWith("dm-", StringComparison.Ordinal)
                || lower.StartsWith("sr", StringComparison.Ordinal)
                || lower.StartsWith("zram", StringComparison.Ordinal)
                || lower.StartsWith("nbd", StringComparison.Ordinal)
                || lower.StartsWith("fd", StringComparison.Ordinal);
        }

        private HardwareComponentValue ReadMac()
        {
            const HardwareComponent component = HardwareComponent.Mac;
            var netRoot = PathOf("sys/class/net");
            if (!Directory.Exists(netRoot))
            {
                return HardwareComponentValue.Unavailable(component, "未找到 /sys/class/net。");
            }

            var values = new List<string>();
            foreach (var directory in Directory.GetDirectories(netRoot))
            {
                var name = Path.GetFileName(directory);
                if (IsVirtualInterface(name))
                {
                    continue;
                }

                var physicalHint = Directory.Exists(Path.Combine(directory, "device"))
                    || name.StartsWith("eth", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("wlan", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("wl", StringComparison.OrdinalIgnoreCase);

                if (!physicalHint)
                {
                    continue;
                }

                var mac = NormalizeMac(ReadLine($"sys/class/net/{name}/address"));
                if (mac != null)
                {
                    values.Add(mac);
                }
            }

            var distinct = values
                .Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToList();

            return distinct.Count == 0
                ? HardwareComponentValue.Unavailable(component, "未读取到物理网卡 MAC。")
                : HardwareComponentValue.Available(component, string.Join("+", distinct));
        }

        private HardwareComponentValue ReadGpu()
        {
            const HardwareComponent component = HardwareComponent.Gpu;
            var drmRoot = PathOf("sys/class/drm");
            if (!Directory.Exists(drmRoot))
            {
                return HardwareComponentValue.Unavailable(component, "未找到 /sys/class/drm。");
            }

            var values = new List<string>();
            foreach (var directory in Directory.GetDirectories(drmRoot))
            {
                var name = Path.GetFileName(directory);
                if (!CardRegex.IsMatch(name))
                {
                    continue;
                }

                var uevent = ReadText($"sys/class/drm/{name}/device/uevent");
                var pciId = ReadKeyValue(uevent, "PCI_ID");
                if (pciId != null)
                {
                    var normalized = Normalize(pciId);
                    if (normalized != null)
                    {
                        values.Add(normalized);
                    }

                    continue;
                }

                var fallback = HardwareValueNormalizer.Combine(
                    Normalize(ReadLine($"sys/class/drm/{name}/device/vendor")),
                    Normalize(ReadLine($"sys/class/drm/{name}/device/device")));
                if (fallback != null)
                {
                    values.Add(fallback);
                }
            }

            var distinct = values
                .Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToList();

            return distinct.Count == 0
                ? HardwareComponentValue.Unavailable(component, "未读取到显卡设备标识。")
                : HardwareComponentValue.Available(component, string.Join("+", distinct));
        }

        private HardwareComponentValue ReadOsProductId()
        {
            const HardwareComponent component = HardwareComponent.WindowsProductId;
            var text = ReadText("etc/os-release");
            if (string.IsNullOrWhiteSpace(text))
            {
                return HardwareComponentValue.Unavailable(component, "未读取到 /etc/os-release。");
            }

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in text.Split('\n'))
            {
                var separator = line.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                var key = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim().Trim('"', '\'');
                if (key.Length > 0 && value.Length > 0)
                {
                    values[key] = value;
                }
            }

            var combined = HardwareValueNormalizer.Combine(
                Normalize(values.GetValueOrDefault("ID")),
                Normalize(values.GetValueOrDefault("VERSION_ID")));

            return combined == null
                ? HardwareComponentValue.Unavailable(component, "未从 /etc/os-release 解析出系统标识。")
                : HardwareComponentValue.Available(component, combined);
        }

        private string? FindRootDevice()
        {
            var mounts = ReadText("proc/self/mounts") ?? ReadText("proc/mounts");
            if (mounts == null)
            {
                return null;
            }

            foreach (var line in mounts.Split('\n'))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length >= 2 && fields[1] == "/")
                {
                    return fields[0];
                }
            }

            return null;
        }

        private string? FindRootVolumeUuid(string device)
        {
            var byUuid = PathOf("dev/disk/by-uuid");
            if (!Directory.Exists(byUuid))
            {
                return null;
            }

            try
            {
                var fullDevice = Path.GetFullPath(device);
                foreach (var link in Directory.GetFiles(byUuid))
                {
                    var target = File.ResolveLinkTarget(link, true);
                    if (target != null
                        && string.Equals(Path.GetFullPath(target.FullName), fullDevice, StringComparison.Ordinal))
                    {
                        return Normalize(Path.GetFileName(link));
                    }
                }
            }
            catch (Exception)
            {
                // 某些设备路径在伪文件系统/容器中不可解析，直接当作不可用。
            }

            return null;
        }

        private IReadOnlyList<string> ResolveBlockDeviceNames(string device)
        {
            var name = Path.GetFileName(device);
            if (string.IsNullOrEmpty(name))
            {
                return Array.Empty<string>();
            }

            if (name.StartsWith("dm-", StringComparison.Ordinal)
                || device.StartsWith("/dev/mapper/", StringComparison.Ordinal))
            {
                var dmName = name;
                if (!dmName.StartsWith("dm-", StringComparison.Ordinal))
                {
                    try
                    {
                        var target = File.ResolveLinkTarget(device, true);
                        if (target != null)
                        {
                            dmName = Path.GetFileName(target.FullName);
                        }
                    }
                    catch (Exception)
                    {
                        // 保持原始名字。
                    }
                }

                var slaves = ReadSlaveNames(dmName);
                return slaves.Count > 0 ? slaves : new[] { dmName };
            }

            var nvme = NvmeRegex.Match(name);
            if (nvme.Success)
            {
                return new[] { nvme.Groups[1].Value };
            }

            var mmc = MmcRegex.Match(name);
            if (mmc.Success)
            {
                return new[] { mmc.Groups[1].Value };
            }

            var sd = SdRegex.Match(name);
            if (sd.Success)
            {
                return new[] { sd.Groups[1].Value };
            }

            return new[] { name };
        }

        private IReadOnlyList<string> ReadSlaveNames(string dmName)
        {
            var slavesPath = PathOf($"sys/block/{dmName}/slaves");
            if (!Directory.Exists(slavesPath))
            {
                return Array.Empty<string>();
            }

            return Directory.GetDirectories(slavesPath)
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrEmpty(name))
                .Select(name => name!)
                .ToList();
        }

        private static bool IsVirtualInterface(string name)
        {
            if (name.Equals("lo", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var lower = name.ToLowerInvariant();
            return lower.StartsWith("veth", StringComparison.Ordinal)
                || lower.StartsWith("docker", StringComparison.Ordinal)
                || lower.StartsWith("br-", StringComparison.Ordinal)
                || lower.StartsWith("virbr", StringComparison.Ordinal)
                || lower.StartsWith("tun", StringComparison.Ordinal)
                || lower.StartsWith("tap", StringComparison.Ordinal)
                || lower.StartsWith("wg", StringComparison.Ordinal)
                || lower.StartsWith("bond", StringComparison.Ordinal)
                || lower.StartsWith("dummy", StringComparison.Ordinal)
                || lower.StartsWith("vmnet", StringComparison.Ordinal)
                || lower.StartsWith("vboxnet", StringComparison.Ordinal)
                || lower.StartsWith("tailscale", StringComparison.Ordinal)
                || lower.StartsWith("zt", StringComparison.Ordinal)
                || lower.StartsWith("ppp", StringComparison.Ordinal)
                || lower.StartsWith("sit", StringComparison.Ordinal)
                || lower.StartsWith("ip6tnl", StringComparison.Ordinal)
                || lower.StartsWith("gre", StringComparison.Ordinal)
                || lower.StartsWith("erspan", StringComparison.Ordinal)
                || lower.StartsWith("ifb", StringComparison.Ordinal)
                || lower.StartsWith("nlmon", StringComparison.Ordinal)
                || lower.StartsWith("can", StringComparison.Ordinal);
        }

        private static string? ReadKeyValue(string? content, string key)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return null;
            }

            foreach (var line in content.Split('\n'))
            {
                var separator = line.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                if (line[..separator].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    return line[(separator + 1)..].Trim();
                }
            }

            return null;
        }

        private string PathOf(string relative)
            => Path.Combine(_root, relative);

        private string? ReadText(string relative)
        {
            try
            {
                var path = PathOf(relative);
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private string? ReadLine(string relative)
            => ReadText(relative)?.Trim();

        private static string? Normalize(string? value)
            => HardwareValueNormalizer.Normalize(value);

        private static string? NormalizeUuid(string? value)
            => HardwareValueNormalizer.NormalizeUuid(value);

        private static string? NormalizeMac(string? value)
            => HardwareValueNormalizer.NormalizeMac(value);
    }
}
