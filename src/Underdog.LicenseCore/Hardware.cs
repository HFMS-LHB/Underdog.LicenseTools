using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Underdog.LicenseClient
{
    /// <summary>
    /// 可参与机器码生成的硬件项。可以按位组合，例如
    /// <c>HardwareComponent.SystemUuid | HardwareComponent.Cpu</c>。
    /// </summary>
    [Flags]
    public enum HardwareComponent
    {
        /// <summary>不选择任何硬件项。</summary>
        None = 0,

        /// <summary>主板 UUID（SMBIOS，Windows WMI / Linux DMI）。</summary>
        SystemUuid = 1 << 0,

        /// <summary>整机序列号（Windows WMI / Linux DMI）。</summary>
        SystemSerial = 1 << 1,

        /// <summary>主板序列号（Windows WMI / Linux DMI）。</summary>
        BaseBoard = 1 << 2,

        /// <summary>BIOS 序列号或版本（Windows WMI / Linux DMI）。</summary>
        Bios = 1 << 3,

        /// <summary>CPU 序列号或稳定签名（Windows ProcessorId / Linux /proc/cpuinfo）。</summary>
        Cpu = 1 << 4,

        /// <summary>系统安装标识（Windows MachineGuid / Linux machine-id），重装系统后会变化。</summary>
        MachineGuid = 1 << 5,

        /// <summary>系统盘卷标识（Windows 卷序列号 / Linux 根文件系统 UUID），格式化/重装系统后会变化。</summary>
        SystemVolume = 1 << 6,

        /// <summary>系统盘物理硬盘序列号，更换硬盘后会变化。</summary>
        Disk = 1 << 7,

        /// <summary>物理网卡 MAC 地址，容易受坞站、虚拟网卡和随机 MAC 影响。</summary>
        Mac = 1 << 8,

        /// <summary>显卡设备 ID，容易受驱动/显卡变化影响。</summary>
        Gpu = 1 << 9,

        /// <summary>操作系统产品标识（Windows ProductId / Linux os-release），重装/升级后会变化。</summary>
        WindowsProductId = 1 << 10,

        /// <summary>默认组合：只使用重启后稳定的硬件项。</summary>
        Default = SystemUuid | SystemSerial | BaseBoard | Bios | Cpu,

        /// <summary>全部硬件项。</summary>
        All = SystemUuid | SystemSerial | BaseBoard | Bios | Cpu | MachineGuid
              | SystemVolume | Disk | Mac | Gpu | WindowsProductId,
    }

    /// <summary>
    /// 硬件项的稳定性等级，用于在 UI 和文档中提示用户。
    /// </summary>
    public enum HardwareStability
    {
        /// <summary>重启、重装系统后通常不变。</summary>
        Stable = 0,

        /// <summary>重装系统后会变化。</summary>
        ReinstallSensitive = 1,

        /// <summary>更换对应硬件后会变化。</summary>
        HardwareSensitive = 2,

        /// <summary>容易受驱动、坞站、虚拟设备或随机地址影响，不建议使用。</summary>
        Volatile = 3,
    }

    /// <summary>
    /// 描述一个硬件项：在机器码中使用的稳定编码、显示名称和稳定性。
    /// </summary>
    public sealed class HardwareComponentDescriptor
    {
        internal HardwareComponentDescriptor(
            HardwareComponent component,
            string code,
            string displayName,
            string description,
            HardwareStability stability,
            bool isDefault)
        {
            Component = component;
            Code = code;
            DisplayName = displayName;
            Description = description;
            Stability = stability;
            IsDefault = isDefault;
        }

        /// <summary>硬件项标志。</summary>
        public HardwareComponent Component { get; }

        /// <summary>写入机器码的稳定编码（ASCII，不随版本变化）。</summary>
        public string Code { get; }

        /// <summary>显示名称。</summary>
        public string DisplayName { get; }

        /// <summary>说明。</summary>
        public string Description { get; }

        /// <summary>稳定性等级。</summary>
        public HardwareStability Stability { get; }

        /// <summary>是否属于默认组合。</summary>
        public bool IsDefault { get; }

        /// <summary>稳定性描述。</summary>
        public string StabilityText => Stability switch
        {
            HardwareStability.Stable => "稳定",
            HardwareStability.ReinstallSensitive => "重装系统会变",
            HardwareStability.HardwareSensitive => "更换硬件会变",
            _ => "易变，不推荐",
        };
    }

    /// <summary>
    /// 硬件项清单。机器码内部只记录 <see cref="HardwareComponentDescriptor.Code"/>，
    /// 因此增删硬件项、修改默认组合都不会影响已经签发的旧机器码。
    /// </summary>
    public static class HardwareComponentCatalog
    {
        private static readonly HardwareComponentDescriptor[] Descriptors =
        [
            new(HardwareComponent.SystemUuid, "UUID", "主板 UUID",
                "SMBIOS 整机 UUID（Windows WMI / Linux DMI），同一台机器重启不变，同型号不同机器唯一。",
                HardwareStability.Stable, true),
            new(HardwareComponent.SystemSerial, "SYS", "整机序列号",
                "整机序列号（Windows WMI / Linux DMI），品牌机通常是服务编号。",
                HardwareStability.Stable, true),
            new(HardwareComponent.BaseBoard, "BB", "主板序列号",
                "主板序列号（Windows WMI / Linux DMI）；序列号为占位值时改用主板厂商+型号。",
                HardwareStability.Stable, true),
            new(HardwareComponent.Bios, "BIOS", "BIOS 序列号",
                "BIOS 序列号或版本（Windows WMI / Linux DMI）；序列号为占位值时改用厂商+版本。",
                HardwareStability.Stable, true),
            new(HardwareComponent.Cpu, "CPU", "CPU 序列号",
                "Windows ProcessorId / Linux /proc/cpuinfo 稳定签名；多路/多核会合并排序。",
                HardwareStability.Stable, true),
            new(HardwareComponent.MachineGuid, "MG", "系统安装标识",
                "Windows MachineGuid / Linux machine-id；唯一性好，但重装系统会变。",
                HardwareStability.ReinstallSensitive, false),
            new(HardwareComponent.SystemVolume, "VOL", "系统盘卷标识",
                "Windows 卷序列号 / Linux 根文件系统 UUID；格式化或重装系统会变。",
                HardwareStability.ReinstallSensitive, false),
            new(HardwareComponent.Disk, "DISK", "系统盘硬盘序列号",
                "Windows 所在物理硬盘 / Linux 根磁盘的序列号，更换硬盘会变。",
                HardwareStability.HardwareSensitive, false),
            new(HardwareComponent.Mac, "MAC", "物理网卡 MAC",
                "只取物理网卡并按 MAC 排序；坞站、USB 网卡、虚拟网卡和随机 MAC 都会影响结果，默认不启用。",
                HardwareStability.Volatile, false),
            new(HardwareComponent.Gpu, "GPU", "显卡设备 ID",
                "物理显卡的 PNP/PCI ID 排序合并；驱动重装、外接显卡、远程桌面都可能影响结果，默认不启用。",
                HardwareStability.Volatile, false),
            new(HardwareComponent.WindowsProductId, "OS", "操作系统产品 ID",
                "Windows ProductId / Linux os-release；重装或升级系统后会变。",
                HardwareStability.ReinstallSensitive, false),
        ];

        private static readonly Dictionary<string, HardwareComponentDescriptor> ByCode =
            Descriptors.ToDictionary(d => d.Code, d => d, StringComparer.OrdinalIgnoreCase);

        /// <summary>按固定顺序排列的全部硬件项。</summary>
        public static IReadOnlyList<HardwareComponentDescriptor> All => Descriptors;

        /// <summary>按标志顺序枚举选中的硬件项（组合标志会被展开，未知标志会被忽略）。</summary>
        public static IEnumerable<HardwareComponentDescriptor> Enumerate(HardwareComponent components)
        {
            foreach (var descriptor in Descriptors)
            {
                if ((components & descriptor.Component) == descriptor.Component)
                {
                    yield return descriptor;
                }
            }
        }

        /// <summary>取得单个硬件项的描述。</summary>
        public static HardwareComponentDescriptor Get(HardwareComponent component)
        {
            foreach (var descriptor in Descriptors)
            {
                if (descriptor.Component == component)
                {
                    return descriptor;
                }
            }

            throw new ArgumentOutOfRangeException(nameof(component), component, "不是单个硬件项。");
        }

        /// <summary>按机器码中的编码查找硬件项。</summary>
        public static bool TryGetByCode(string? code, out HardwareComponentDescriptor? descriptor)
        {
            if (!string.IsNullOrEmpty(code) && ByCode.TryGetValue(code, out var found))
            {
                descriptor = found;
                return true;
            }

            descriptor = null;
            return false;
        }
    }

    /// <summary>
    /// 单个硬件项的采集结果。Value 已经过规范化（去空白、统一大写），可以直接参与比对。
    /// </summary>
    public sealed class HardwareComponentValue
    {
        internal HardwareComponentValue(HardwareComponent component, string? value, string? error)
        {
            Component = component;
            Value = value;
            Error = error;
        }

        /// <summary>硬件项。</summary>
        public HardwareComponent Component { get; }

        /// <summary>机器码中使用的编码。</summary>
        public string Code => HardwareComponentCatalog.Get(Component).Code;

        /// <summary>显示名称。</summary>
        public string DisplayName => HardwareComponentCatalog.Get(Component).DisplayName;

        /// <summary>规范化后的硬件值；未采集到时为 null。</summary>
        public string? Value { get; }

        /// <summary>采集失败原因；成功时为 null。</summary>
        public string? Error { get; }

        /// <summary>是否采集到了有效值。</summary>
        public bool IsAvailable => !string.IsNullOrEmpty(Value);

        internal static HardwareComponentValue Available(HardwareComponent component, string value)
            => new(component, value, null);

        internal static HardwareComponentValue Unavailable(HardwareComponent component, string? error = null)
            => new(component, null, error);
    }

    /// <summary>
    /// 机器码生成选项。
    /// </summary>
    public sealed class HardwareOptions
    {
        /// <summary>环境变量名：在 Linux 容器（如 Docker）中通过只读挂载宿主机路径采集真实硬件码时设置，例如 /host。</summary>
        public const string HostRootEnvVar = "UNDERDOG_HOST_ROOT";

        /// <summary>Windows 默认选项：稳定硬件 5 项，自动 N-1 容错（采集 ≥3 项时允许 1 项变更，防换单件误锁）。</summary>
        public static HardwareOptions Default => new()
        {
            Components = HardwareComponent.Default,
            RequiredMatchCount = -1,
        };

        /// <summary>Windows 严格选项：稳定硬件 5 项，要求全部一致。</summary>
        public static HardwareOptions StrictDefault => new()
        {
            Components = HardwareComponent.Default,
            RequiredMatchCount = 0,
        };

        /// <summary>Linux 默认选项（非 root 友好）：machine-id、CPU、系统盘序列号、物理网卡 MAC，自动 N-1 容错。</summary>
        public static HardwareOptions LinuxDefault => new()
        {
            Components = HardwareComponent.MachineGuid | HardwareComponent.Cpu | HardwareComponent.Disk | HardwareComponent.Mac,
            RequiredMatchCount = -1,
        };

        /// <summary>Linux 严格选项：machine-id、CPU、系统盘序列号、物理网卡 MAC，要求全部一致。</summary>
        public static HardwareOptions StrictLinuxDefault => new()
        {
            Components = HardwareComponent.MachineGuid | HardwareComponent.Cpu | HardwareComponent.Disk | HardwareComponent.Mac,
            RequiredMatchCount = 0,
        };

        /// <summary>按当前操作系统返回推荐默认选项。</summary>
        public static HardwareOptions PlatformDefault
            => OperatingSystem.IsLinux() ? LinuxDefault : Default;

        /// <summary>
        /// 参与机器码的硬件项。未采集到值的项会自动从机器码中省略，
        /// 但机器码会记录实际参与的项目，因此之后修改默认组合不会影响旧机器码。
        /// </summary>
        public HardwareComponent Components { get; set; } = HardwareComponent.Default;

        /// <summary>
        /// 授权校验时要求匹配的硬件项数量：
        /// <list type="bullet">
        /// <item><description><c>0</c>：要求全部一致。</description></item>
        /// <item><description><c>&lt; 0</c>（如 <c>-1</c>）：自动容错（采集项 ≥ 3 时取 N-1，≤ 2 时要求全部一致）。</description></item>
        /// <item><description><c>&gt; 0</c>：显式指定最少匹配项数。</description></item>
        /// </list>
        /// </summary>
        public int RequiredMatchCount { get; set; } = -1;

        /// <summary>
        /// Linux 宿主机根目录前缀（可选）。用于 Docker 等容器环境只读挂载宿主机 /etc、/sys、/proc 路径，
        /// 例如 <c>/host</c>。为空时自动读取环境变量 <see cref="HostRootEnvVar"/>，未设置则默认 <c>/</c>。
        /// </summary>
        public string? HostRootPath { get; set; }

        /// <summary>根据实际采集到的硬件项数计算落地写入机器码的具体匹配要求数（0 表示全部一致）。</summary>
        public int ResolveRequiredMatchCount(int availableCount)
        {
            if (availableCount <= 0)
            {
                return 0;
            }

            if (RequiredMatchCount < 0)
            {
                // 仅在采集项 ≥ 3 时启用 N-1 容错；≤ 2 项时要求全部一致，避免退化为仅匹配非唯一的 CPU 型号。
                return availableCount >= 3 ? availableCount - 1 : 0;
            }

            return RequiredMatchCount == 0 || RequiredMatchCount >= availableCount
                ? 0
                : RequiredMatchCount;
        }
    }

    /// <summary>
    /// 硬件值规范化工具。机器码的可重复性依赖这里的规则保持稳定。
    /// </summary>
    internal static class HardwareValueNormalizer
    {
        private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex MacRegex = new(
            @"^[0-9A-F]{2}(?:[-:]?[0-9A-F]{2}){5}$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex VolumeSerialRegex = new(
            @"^[0-9A-F]{1,16}$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
        {
            "0",
            "N/A",
            "NA",
            "NONE",
            "NULL",
            "UNKNOWN",
            "INVALID",
            "NOT APPLICABLE",
            "NOT SPECIFIED",
            "NOT AVAILABLE",
            "NO",
            "TO BE FILLED BY O.E.M.",
            "TO BE FILLED BY O.E.M",
            "TO BE FILLED BY OEM.",
            "TO BE FILLED BY OEM",
            "DEFAULT STRING",
            "SYSTEM SERIAL NUMBER",
            "SERIAL NUMBER",
            "BASE BOARD SERIAL NUMBER",
            "CHASSIS SERIAL NUMBER",
            "OEM",
            "O.E.M.",
            "00000000",
            "000000000000",
            "FFFFFFFF",
            "FFFFFFFFFFFFFFFF",
            "00000000-0000-0000-0000-000000000000",
            "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF",
            "03000200-0400-0500-0006-000700080009",
        };

        /// <summary>去掉控制字符和多余空白，统一大写；空值和常见占位值返回 null。</summary>
        public static string? Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var cleaned = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
            cleaned = Whitespace.Replace(cleaned, " ");
            if (cleaned.Length == 0 || Placeholders.Contains(cleaned))
            {
                return null;
            }

            return cleaned.ToUpperInvariant();
        }

        /// <summary>把多个已规范化的字段用 | 连接，忽略 null。</summary>
        public static string? Combine(params string?[] parts)
        {
            var valid = parts.Where(p => !string.IsNullOrEmpty(p)).ToArray();
            return valid.Length == 0 ? null : string.Join("|", valid);
        }

        /// <summary>规范化 UUID；不是合法 GUID 或为空 GUID 时返回 null。</summary>
        public static string? NormalizeUuid(string? value)
        {
            var normalized = Normalize(value);
            if (normalized == null)
            {
                return null;
            }

            normalized = normalized.Trim('{', '}', ' ');
            if (!Guid.TryParse(normalized, out var guid) || guid == Guid.Empty)
            {
                return null;
            }

            return guid.ToString("D").ToUpperInvariant();
        }

        /// <summary>把 MAC 规范化为 12 位大写十六进制；全 0/全 F 视为无效。</summary>
        public static string? NormalizeMac(string? value)
        {
            var normalized = Normalize(value);
            if (normalized == null || !MacRegex.IsMatch(normalized))
            {
                return null;
            }

            var compact = normalized.Replace(":", string.Empty).Replace("-", string.Empty);
            if (compact.All(c => c == '0') || compact.All(c => c == 'F'))
            {
                return null;
            }

            return compact;
        }

        /// <summary>规范化卷序列号（十六进制）。</summary>
        public static string? NormalizeVolumeSerial(string? value)
        {
            var normalized = Normalize(value);
            if (normalized == null || !VolumeSerialRegex.IsMatch(normalized))
            {
                return null;
            }

            return normalized;
        }
    }
}
