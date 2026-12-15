# Underdog.LicenseClient

跨平台 .NET 离线授权客户端库（v3），支持 Windows 与 Linux（x64 / ARM64），用于采集稳定硬件指纹生成 `UGM3` 机器码、验签 `UGL3` 全载荷 RSA-SHA256 授权码，并维护防篡改高水位时间防时钟回拨。

## 核心特性

- **全载荷 RSA-SHA256 防篡改（`UGL3`）**：硬件指纹、有效期、永久标记、产品标识、授权范围、提前预警天数与扩展字段全部纳入 RSA 签名。
- **自描述确定性机器码（`UGM3`）**：记录本次实际参与的硬件编码与规范化值，后续修改默认组合不影响已签发授权。
- **跨平台与自动 `N-1` 容错**：
  - **Windows**：默认使用 `UUID | SYS | BB | BIOS | CPU`，自动 `N-1` 容错；
  - **Linux（非 root 友好）**：默认使用 `MG | CPU | DISK | MAC`，自动 `N-1` 容错；支持通过 `UNDERDOG_HOST_ROOT` / `HardwareOptions.HostRootPath` 在容器中读取只读挂载的宿主机硬件路径。
- **只读 `.lic` + 独立防篡改高水位状态**：Windows 使用 DPAPI 加密保护，Linux 使用机器指纹派生密钥的 HMAC-SHA256 签名封套，默认容忍 10 分钟正常校时抖动。
- **多目标框架**：支持 `net8.0`、`net10.0`、`net11.0`。

## 主要 API

```csharp
// 生成 UGM3 机器码（按平台默认配置或自定义选项）
string GenSerialNo();
string GenSerialNo(HardwareOptions options);

// 采集本机硬件信息（用于界面展示与排查）
IReadOnlyList<HardwareComponentValue> GetMachineInfo(HardwareOptions? options = null);

// 解析 UGM3 机器码内容
SerialNoDetail? GetSerialNoDetail(string? serialNo);

// 校验 UGL3 授权（不维护状态文件）
bool VerifyLicense(string? licenseToken, string? publicKeyPem, LicenseValidationOptions? options = null);
LicenseVerificationResult VerifyLicenseDetail(string? licenseToken, string? publicKeyPem, LicenseValidationOptions? options = null);

// 推荐：校验 UGL3 授权并维护独立防回拨高水位状态文件（不改写 .lic）
LicenseVerificationResult VerifyAndTrack(
    string? licenseToken,
    string? publicKeyPem,
    string statePath,
    LicenseValidationOptions? options = null);
```

## 快速示例

```csharp
using Underdog.LicenseClient;

// 1. 生成本机机器码
var machineCode = LicenseClient.GenSerialNo();

// 2. 校验授权并防时钟回拨
var result = LicenseClient.VerifyAndTrack(
    licenseToken: File.ReadAllText("license.lic"),
    publicKeyPem: EmbeddedPublicKeyPem,
    statePath: Path.Combine(appDataDir, "license.state"),
    options: new LicenseValidationOptions
    {
        ExpectedProduct = "MyApp",
        ExpectedScope = LicenseScopes.Standalone,
    });

if (!result.IsValid)
{
    Console.WriteLine(result.ToDisplayString());
    return;
}

if (result.Status == LicenseStatus.ExpiringSoon)
{
    Console.WriteLine($"授权即将到期，剩余 {result.RemainingDays} 天。");
}
```

完整协议说明、C/S 架构集成与跨平台发证工具使用说明请参见仓库根目录 [README.md](https://github.com/HFMS-LHB/Underdog.LicenseTools/blob/main/README.md)。
