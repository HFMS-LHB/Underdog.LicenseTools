# Underdog.LicenseClient

离线授权客户端库，用于生成机器码和校验授权文件。仅支持 Windows。

## 特性

- 机器码由可配置的硬件项生成，默认只使用重启后稳定的硬件（主板 UUID、整机序列号、主板序列号、BIOS 序列号、CPU 序列号）。
- 机器码自描述：内部记录本次实际参与的硬件项和值，校验时按记录逐项比对，修改默认组合不会影响已签发的机器码。
- 同一硬件 + 同一硬件组合生成完全相同的机器码（确定性 AES Key/IV）。
- 提供逐项硬件比对详情，便于定位授权失败原因。
- 当前机器码格式为 `UGL2`；旧版 v1 机器码不再支持，需要使用当前版本重新生成。
- 旧的 `ComputerHelper` 已移除，请使用 `LicenseClient.GetMachineInfo` 或 `HardwareCollector`。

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
