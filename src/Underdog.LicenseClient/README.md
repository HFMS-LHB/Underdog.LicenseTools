# Underdog.LicenseClient

离线授权客户端库，用于生成机器码和校验授权文件。支持 Windows 和 Linux（x64）。

## 特性

- 机器码由可配置的硬件项生成，默认只使用重启后稳定的硬件（主板 UUID、整机序列号、主板序列号、BIOS 序列号、CPU 序列号）。
- 机器码自描述：内部记录本次实际参与的硬件项和值，校验时按记录逐项比对，修改默认组合不会影响已签发的机器码。
- 同一硬件 + 同一硬件组合生成完全相同的机器码（确定性 AES Key/IV）。
- 提供逐项硬件比对详情，便于定位授权失败原因。
- 当前机器码格式为 `UGL2`；旧版 v1 机器码不再支持，需要使用当前版本重新生成。
- 旧的 `ComputerHelper` 已移除，请使用 `LicenseClient.GetMachineInfo` 或 `HardwareCollector`。
- Windows 使用 WMI/注册表/Win32；Linux 使用 `/proc`、`/sys`、`/etc`，不依赖 Windows API。
- Linux 默认硬件组合为 `MG + CPU + DISK`（machine-id、`/proc/cpuinfo` 稳定签名、根磁盘序列号）。

## 主要 API

```c#
string GenSerialNo();
string GenSerialNo(HardwareOptions options);

IReadOnlyList<HardwareComponentValue> GetMachineInfo(HardwareOptions? options = null);
SerialNoDetail? GetSerialNoDetail(string serialNo);

bool VerifyLicense(string license, string publicKey);
LicenseVerificationResult VerifyLicenseDetail(string license, string publicKey);
bool UpdateVerifyTime(string license, string path);
```

## 示例

```c#
using Underdog.LicenseClient;

var options = new HardwareOptions
{
    Components = HardwareComponent.SystemUuid | HardwareComponent.Cpu,
};

var serialNo = LicenseClient.GenSerialNo(options);
var detail = LicenseClient.GetSerialNoDetail(serialNo);
Console.WriteLine(detail?.ToDisplayString());

var result = LicenseClient.VerifyLicenseDetail(license, publicKey);
if (!result.IsValid)
{
    Console.WriteLine(result.ToDisplayString());
}
```

更多说明见仓库根目录的 README。

## Linux

- `GenSerialNo()` 在 Linux 上自动使用 `HardwareOptions.LinuxDefault`；
- `VerifyLicenseDetail()` 在 Linux 上使用 Linux 硬件 provider；
- Linux 可读取 DMI（`/sys/class/dmi/id/*`）、machine-id、`/proc/cpuinfo`、根磁盘序列号和网卡 MAC；
- 部分发行版的 DMI 字段只有 root 可读，所以默认不使用 `UUID/SYS/BB/BIOS`；
- Linux 与 Windows 的机器码绑定不同平台的硬件值，双系统需要分别生成、分别签发。
