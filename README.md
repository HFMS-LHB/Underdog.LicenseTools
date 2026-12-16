# Underdog.LicenseTools

**Underdog.LicenseTools** 是一套轻量级、跨平台、零第三方加密依赖的 **.NET 离线软件授权工具集**（v3），配套提供名为 **「码上授权」** 的跨平台签发应用（Windows / Android）。

无需部署在线授权服务器，即可同时支持**单机桌面软件**与 **C/S 架构（服务端 + 终端设备）** 的硬件绑定、试用/正式/永久授权、到期预警与离线防时钟回拨校验。

---

## 核心特性

- **全载荷 RSA-SHA256 签名（UGL3 协议）**：将硬件指纹、生效/到期时间、永久标记、产品标识、授权范围、提前预警天数、客户信息与自定义扩展字段整体纳入 RSA 签名，彻底杜绝离线篡改有效期或字段。
- **跨平台稳定硬件指纹与自动 `N-1` 容错**：支持 Windows（WMI / 注册表 / Win32）与 Linux（`/etc`、`/proc`、`/sys`，非 root 友好）；自动过滤占位值、多实例排序归一化，采集 ≥ 3 项时默认启用 `N-1` 容错，避免单件硬件维修误锁；支持通过 `UNDERDOG_HOST_ROOT` 在容器（如 Docker）中读取只读挂载的宿主机硬件指纹。
- **单机与 C/S 架构通吃**：内置 `standalone`、`server`、`device` 授权范围、`trial` / `official` 授权类型、永久授权、提前预警（`warnDays`）以及通用键值字典 `claims`（如 `maxDevices`、`deviceModel`、`features`），并提供跨端硬件指纹比对 `LicenseCore.MatchHardware`。
- **只读 `.lic` + 独立防篡改高水位状态**：校验时不修改原始授权文件；防时钟回拨状态独立落盘（Windows 使用 DPAPI 保护，Linux 使用机器指纹派生密钥的 HMAC-SHA256 签名封套），默认容忍 10 分钟正常校时抖动。
- **零外部加密依赖 & 多目标框架**：核心库与签名库仅依赖 .NET BCL（`System.Security.Cryptography`、`System.Text.Json`），同时面向 `net8.0`、`net10.0`、`net11.0` 发布 NuGet 包。
- **跨平台签发工具「码上授权」（.NET MAUI）**：同时支持 Windows 与 Android，内置密钥管理（生成、保存、编辑、重命名、删除）、场景快捷模板、单条/多行批量签发、即时验签、深浅主题与 WebDAV 云备份合并恢复。

---

## 仓库结构

| 路径 | 目标框架 | 职责说明 | 是否分发给客户 |
| --- | --- | --- | --- |
| `src/Underdog.LicenseCore` | `net8.0;net10.0;net11.0` | 跨平台核心库：`UGM3` 机器码编解码、`UGL3` 载荷解析与 RSA-SHA256 验签、跨端硬件比对（无平台依赖） | 是 |
| `src/Underdog.LicenseClient` | `net8.0;net10.0;net11.0` | 客户端集成库：Windows / Linux 硬件采集、本机授权校验、`VerifyAndTrack` 防回拨高水位维护 | 是 |
| `src/Underdog.LicenseSigning` | `net8.0;net10.0;net11.0` | 厂商侧签发库：RSA 密钥对生成、签发 `UGL3` 授权码、解析授权载荷 | **否（仅厂商侧使用）** |
| `src/Underdog.LicenseGenerator.Maui` | `net11.0-windows10.0.19041.0`<br>`net11.0-android` | 跨平台发证工具「码上授权」：Windows 桌面端与 Android 移动端发证、密钥管理与 WebDAV 备份 | **否（仅厂商侧使用）** |
| `src/samples/Underdog.LicenseClient.Avalonia` | `net11.0` | Avalonia 桌面/CLI 示例（Windows / Linux x64 采码与验签演示） | 示例项目 |
| `src/Underdog.LicenseClient.Tests` | `net11.0` | xUnit 单元测试（机器码、跨端比对、签发/验签、高水位回拨、Linux 硬件与容器前缀采集） | 仅开发测试 |
| `src/Underdog.LicenseTools.slnx` | — | 解决方案文件（.NET 11 SDK，`slnx` 格式） | — |

> 注：`src/Underdog.LicenseGenerator` 为历史 WPF 原型，已归档且不参与解决方案构建；Windows 端请统一使用 `Underdog.LicenseGenerator.Maui`。

---

## v3 离线授权协议

### 1. 机器码格式（`UGM3`）

```text
UGM3.<Base64Url(UTF8(JSON))>
```

JSON 载荷结构（自描述、按固定硬件编码顺序序列化，同一硬件组合结果完全确定）：

```json
{
  "requiredMatchCount": 4,
  "components": {
    "UUID": "4C4C4544-0052-3310-8047-B3C04F4A5933",
    "SYS": "ABC1234",
    "BB": "CN0ABC123",
    "BIOS": "DELL-2.18.0",
    "CPU": "BFEBFBFF000906EA"
  }
}
```

- 校验端无需预先约定硬件组合，只按机器码中实际记录的编码逐项重新采集并比对；
- 后续调整默认硬件选项，不会影响已经签发的旧授权；
- 某台设备取不到某一项硬件时自动省略该项（至少采集到 1 项即成功）。

### 2. 授权码格式（`UGL3`）

```text
UGL3.<Base64Url(UTF8(PayloadJSON))>.<Base64Url(RSA_SHA256_PKCS1v15_Signature)>
```

签名输入为完整的 ASCII 字符串 `"UGL3." + Base64Url(PayloadJSON)`，任何字段（包括时间、永久标记、扩展声明、硬件指纹）被改动 1 字节都会导致 RSA 验签失败。

载荷字段说明：

```json
{
  "ver": 3,
  "licenseId": "8f2a9c4b1e7d4b3a9f0c1d2e3f4a5b6c",
  "product": "MyApp",
  "scope": "standalone",
  "type": "trial",
  "isPermanent": false,
  "issuedAt": 1767225600,
  "startTime": 1767225600,
  "endTime": 1775001600,
  "warnDays": 15,
  "customer": "Acme Corp",
  "machine": {
    "requiredMatchCount": 4,
    "components": { "UUID": "...", "CPU": "..." }
  },
  "claims": {
    "maxDevices": "5",
    "edition": "pro"
  }
}
```

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `ver` | `int` | 协议版本号，固定为 `3` |
| `licenseId` | `string` | 授权唯一标识（GUID，未指定时自动生成） |
| `product` | `string` | 产品标识（可选；校验时传入 `ExpectedProduct` 可防止跨产品串用） |
| `scope` | `string` | 授权范围：`standalone`（默认单机）/ `server`（服务端）/ `device`（设备终端） |
| `type` | `string` | 授权类型：`trial`（试用）/ `official`（正式） |
| `isPermanent` | `bool` | 是否永久授权（为 `true` 时忽略 `endTime`） |
| `issuedAt` | `long` | 签发时间（UTC Unix 秒），便于业务侧防旧授权覆盖新授权的降级攻击 |
| `startTime` / `endTime` | `long` / `long?` | 生效时间与到期时间（UTC Unix 秒） |
| `warnDays` | `int` | 提前预警天数（默认 `15`，`0` 表示不预警；进入预警期返回 `LicenseStatus.ExpiringSoon`） |
| `customer` | `string?` | 客户名称或备注（可选） |
| `machine` | `object` | 绑定的硬件指纹及最少匹配项数 |
| `claims` | `object` | 自定义扩展键值字典（忽略键名大小写），业务侧可通过 `GetClaim` / `GetIntClaim` 读取 |

### 3. 防时间回拨与安全边界

- 授权文件 `.lic` 全程只读、不回写；
- `LicenseClient.VerifyAndTrack(...)` 在独立状态文件（`statePath`）中维护已观测到的最高 UTC 时间高水位：
  - **Windows**：使用当前用户 DPAPI（`ProtectedData`）加密存储；
  - **Linux**：使用基于机器指纹派生的密钥对 JSON 状态做 HMAC-SHA256 签名防手动编辑；
  - **抖动容忍**：默认容忍 `600` 秒（10 分钟，可通过 `ClockRollbackToleranceSeconds` 调整），避免 NTP 校时或小幅时钟漂移误报。
- **离线授权的客观安全边界**：纯离线环境下无法绝对防御拥有宿主机最高权限的用户反编译/补丁程序，或通过整机快照回滚同时还原系统时间与状态文件。在 C/S 架构中，建议将服务端作为局域网权威时钟，并结合业务库审计日志最大时间戳交叉校验高水位。

---

## 硬件指纹项与默认策略

| 编码 | 硬件项 | Windows 默认 | Linux 默认 | 稳定性 | 采集来源（Windows / Linux） |
| --- | --- | :---: | :---: | --- | --- |
| `UUID` | 主板 UUID | ✓ | | 稳定 | WMI `Win32_ComputerSystemProduct.UUID` / `/sys/class/dmi/id/product_uuid`（部分发行版需 root） |
| `SYS` | 整机序列号 | ✓ | | 稳定 | WMI `Win32_BIOS` / `/sys/class/dmi/id/product_serial` |
| `BB` | 主板序列号 | ✓ | | 稳定 | WMI `Win32_BaseBoard` / `/sys/class/dmi/id/board_serial`（占位值回退厂商+型号） |
| `BIOS` | BIOS 标识 | ✓ | | 稳定 | WMI `Win32_BIOS` / `/sys/class/dmi/id/bios_vendor` + `bios_version` |
| `CPU` | CPU 签名 | ✓ | ✓ | 稳定 | WMI `Win32_Processor.ProcessorId` / `/proc/cpuinfo` 稳定签名 |
| `MG` | 系统安装标识 | | ✓ | 重装系统会变 | 注册表 `MachineGuid` / `/etc/machine-id` |
| `DISK` | 系统盘序列号 | | ✓ | 换硬盘会变 | WMI 物理磁盘 / `/sys/block/<根磁盘>/serial`（支持 NVMe/SATA/mmcblk/LVM） |
| `MAC` | 物理网卡 MAC | | ✓ | 硬件变动敏感 | 物理网卡地址（自动过滤虚拟网卡） / `/sys/class/net/*/address` |
| `VOL` | 系统盘卷标识 | | | 格式化会变 | 卷序列号 / `/dev/disk/by-uuid` 根文件系统 UUID |
| `GPU` | 显卡设备 ID | | | 易变，不推荐 | WMI `Win32_VideoController` / — |
| `OS` | 系统产品标识 | | | 重装/升级会变 | 注册表 `ProductId` / `/etc/os-release` |

### 自动 `N-1` 容错与严格模式

- `HardwareOptions.PlatformDefault`（`LicenseClient.GenSerialNo()` 默认使用）：
  - **Windows**：`UUID | SYS | BB | BIOS | CPU`，`RequiredMatchCount = -1`（采集 ≥ 3 项自动取 `N-1`，≤ 2 项自动要求全部一致）；
  - **Linux**：`MG | CPU | DISK | MAC`（无需 root 权限），同样采用自动 `N-1` 容错。
- 若需要零容错严格绑定，可使用 `HardwareOptions.StrictDefault` / `HardwareOptions.StrictLinuxDefault`（`RequiredMatchCount = 0`）。

### Linux 容器（Docker）宿主机硬件采集

在 Linux 容器中部署时，将宿主机只读路径挂载到容器内（例如 `/host`），并设置环境变量 `UNDERDOG_HOST_ROOT=/host`（或在 `HardwareOptions.HostRootPath` / `LicenseValidationOptions.HostRootPath` 中指定）：

```yaml
environment:
  - UNDERDOG_HOST_ROOT=/host
volumes:
  - /etc/machine-id:/host/etc/machine-id:ro
  - /proc/cpuinfo:/host/proc/cpuinfo:ro
  - /sys/block:/host/sys/block:ro
  - /sys/class/net:/host/sys/class/net:ro
  - /sys/class/dmi/id:/host/sys/class/dmi/id:ro
```

容器根文件系统为 `overlay` 时，`LinuxHardwareProvider` 会自动回退扫描宿主机 `/host/sys/block` 下的物理块设备序列号。

---

## 快速上手

### 1. 安装 NuGet 包

- **客户程序 / 服务端（验签与采码）**：引用 `Underdog.LicenseClient`（自动传递依赖 `Underdog.LicenseCore`）；
- **仅需跨端验签或解析载荷（如移动端/纯管理端）**：引用 `Underdog.LicenseCore`；
- **厂商自建发证服务/工具**：引用 `Underdog.LicenseSigning`（请勿分发给客户）。

```powershell
# 从 NuGet.org 安装
dotnet add package Underdog.LicenseClient

# 或从本地源码打包安装
dotnet pack src\Underdog.LicenseCore -c Release -o artifacts\packages
dotnet pack src\Underdog.LicenseClient -c Release -o artifacts\packages
dotnet pack src\Underdog.LicenseSigning -c Release -o artifacts\packages
dotnet add package Underdog.LicenseClient -v 3.0.0 -s artifacts\packages
```

### 2. 场景 A：单机软件集成

```csharp
using Underdog.LicenseClient;

// 1) 生成本机 UGM3 机器码（发给厂商申请授权）
string machineCode = LicenseClient.GenSerialNo();

// 2) 启动或定时校验授权（不改写 .lic，自动维护独立防回拨高水位状态文件）
var statePath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "MyApp",
    "license.state");

var result = LicenseClient.VerifyAndTrack(
    licenseToken: File.ReadAllText("license.lic"),
    publicKeyPem: EmbeddedPublicKeyPem,
    statePath: statePath,
    options: new LicenseValidationOptions
    {
        ExpectedProduct = "MyApp",
        ExpectedScope = LicenseScopes.Standalone,
        ClockRollbackToleranceSeconds = 600,
    });

switch (result.Status)
{
    case LicenseStatus.Valid:
        // 正常放行
        break;
    case LicenseStatus.ExpiringSoon:
        Console.WriteLine($"授权将于 {result.RemainingDays} 天后到期，请及时续期。");
        break;
    case LicenseStatus.ClockRollback:
        Console.WriteLine("检测到系统时钟回拨，请校准时间。");
        break;
    default:
        Console.WriteLine(result.ToDisplayString());
        break;
}
```

### 3. 场景 B：C/S 架构（服务端集中验核远端设备授权）

服务端自身使用 `LicenseClient.VerifyAndTrack` 校验 `scope = "server"` 授权；当客户在后台统一导入某台远端设备（`scope = "device"`）的授权时，服务端可直接用 `LicenseCore` 验签并与该设备上报的机器码做跨端硬件比对（无需与服务端同平台）：

```csharp
using Underdog.LicenseClient;

// 1) 服务端验签并校验产品、范围与有效期
var check = LicenseCore.VerifySignatureAndMetadata(
    deviceLicenseToken,
    EmbeddedPublicKeyPem,
    new LicenseValidationOptions
    {
        ExpectedProduct = "MyApp",
        ExpectedScope = LicenseScopes.Device,
    });

if (!check.IsValid || check.Payload is null)
{
    Console.WriteLine(check.ToDisplayString());
    return;
}

// 2) 与目标设备上报的 UGM3 机器码做跨端容错比对
var reported = LicenseCore.GetSerialNoDetail(deviceReportedMachineCode);
if (reported is null) return;

var (hardwareValid, matches) = LicenseCore.MatchHardware(
    expected: check.Payload.Machine,
    actual: reported.MachineInfo);

if (hardwareValid)
{
    // 校验通过，可读取自定义扩展字段（如设备型号、最大额度等）
    var maxDevices = check.Payload.GetIntClaim("maxDevices");
}
```

### 4. 场景 C：厂商侧代码签发

```csharp
using Underdog.LicenseClient;
using Underdog.LicenseSigning;

// 1) 生成 RSA-2048 密钥对（私钥仅离线保管于厂商侧，公钥内置到客户端）
var (publicPem, privatePem) = LicenseSigner.GenerateKeyPair(2048);

// 2) 签发 UGL3 授权码
var token = LicenseSigner.IssueLicense(
    new LicenseIssueRequest
    {
        MachineCode = customerMachineCode,
        Product = "MyApp",
        Scope = LicenseScopes.Standalone, // 或 LicenseScopes.Server / LicenseScopes.Device
        Type = LicenseTypes.Trial,        // 或 LicenseTypes.Official
        IsPermanent = false,
        StartTime = DateTimeOffset.UtcNow,
        EndTime = DateTimeOffset.UtcNow.AddDays(90),
        WarnDays = 15,
        Customer = "Acme Corp",
        Claims = new Dictionary<string, string>
        {
            ["edition"] = "pro",
        },
    },
    privatePem);
```

---

## 跨平台发证工具「码上授权」（MAUI）

`Underdog.LicenseGenerator.Maui` 为厂商提供开箱即用的桌面端（Windows）与移动端（Android）发证应用：

- **机器码页**（Windows）：勾选硬件项与匹配策略、采集本机硬件明细、生成/导入/复制/解析 `UGM3` 机器码。
- **授权文件页**：
  - 提供「单机软件」「C/S 服务端」「C/S 设备端」快捷模板按钮，一键切换 `scope` 与默认配置；
  - 支持单条机器码或**多行批量签发**（每行一个 `UGM3` 机器码，批量生成对应多行 `UGL3` 授权码）；
  - 支持试用/正式类型、永久有效开关、一个月/三个月/半年/一年快捷周期、提前预警天数、客户名称与 `key=value` 扩展声明；
  - 一键从密钥库选择私钥/公钥，生成后可复制、保存 `.lic` 或调用系统分享面板发送，并支持「测试授权」即时验签和查看载荷明细。
- **密钥管理页**：保存多组 `[名称 | 私钥 | 公钥]` 记录，支持一键生成 RSA 密钥对、新增、编辑、**重命名**与删除。
- **设置与 WebDAV 备份**：
  - 支持跟随系统 / 浅色 / 深色主题切换；
  - 支持配置 WebDAV 服务器地址与备份文件夹（留空默认 `UnderdogLicense`）、测试连接、手动/变更自动备份密钥记录（`license-keys-{windows|android}-{yyyyMMdd-HHmmss}.json`）及**无覆盖合并恢复**（同名同内容自动跳过，同名不同内容自动改名保留，不删除本机记录）。

### 界面预览

| Android 授权页 | Android 密钥管理 | Windows 授权页 |
| :---: | :---: | :---: |
| ![Android 授权页](doc/assets/ui-maui-android.png) | ![Android 密钥管理](doc/assets/ui-maui-keys.png) | ![Windows 授权页](doc/assets/ui-maui-win-license.png) |

> **私钥安全提示**：当前应用将数据保存在本机应用私有目录（Windows 为 `%LOCALAPPDATA%\Underdog\com.underdog.licensetools\Data`，Android 已设置 `allowBackup=false`）。请妥善保管设备与私钥备份，仅在可信服务器上使用 WebDAV 备份功能。

---

## 开发、测试与发布

### 环境要求

- .NET 11 SDK（见 [`global.json`](global.json)，固定 `11.0.100`）；
- 构建 MAUI 应用需安装对应工作负载（`maui-windows` / `maui-android`），Android 需 JDK 17 与 Android SDK。

### 常用命令

```powershell
# 构建解决方案
dotnet build src\Underdog.LicenseTools.slnx

# 运行单元测试
dotnet test src\Underdog.LicenseClient.Tests\Underdog.LicenseClient.Tests.csproj

# 运行 Windows MAUI 发证工具
dotnet build src\Underdog.LicenseGenerator.Maui\Underdog.LicenseGenerator.Maui.csproj -f net11.0-windows10.0.19041.0

# 打包 NuGet 包（Core / Client / Signing）
dotnet pack src\Underdog.LicenseCore\Underdog.LicenseCore.csproj -c Release -o artifacts\packages
dotnet pack src\Underdog.LicenseClient\Underdog.LicenseClient.csproj -c Release -o artifacts\packages
dotnet pack src\Underdog.LicenseSigning\Underdog.LicenseSigning.csproj -c Release -o artifacts\packages

# 构建 Android Release APK（独立安装/分发，请勿用 Debug fast-deploy APK）
dotnet publish src\Underdog.LicenseGenerator.Maui\Underdog.LicenseGenerator.Maui.csproj -f net11.0-android -c Release

# 运行或发布 Avalonia Linux 示例
dotnet run --project src\samples\Underdog.LicenseClient.Avalonia
dotnet publish src\samples\Underdog.LicenseClient.Avalonia -c Release -r linux-x64 --self-contained true
```

### GitHub Actions 自动发布

[`.github/workflows/release.yml`](.github/workflows/release.yml) 支持按 Tag 前缀分流发布，先执行单元测试，再按标签类型执行对应发布任务：

| Tag 格式 | 示例 | 触发范围 |
| --- | --- | --- |
| `app-v*` | `app-v3.0.1` | 仅构建并发布发证工具安装包（Android APK + Windows MSIX/CER 到 GitHub Release），**不推送 NuGet** |
| `pkg-v*` | `pkg-v3.0.1` | 仅打包并通过 NuGet Trusted Publishing（OIDC）推送 3 个核心 NuGet 包，**不构建 MAUI 安装包** |
| `v*` | `v3.1.0` | 全量发布：先构建发证工具并创建 GitHub Release，完成后自动推送 3 个 NuGet 包 |

```powershell
# 仅发布发证工具（不推 NuGet）
git tag app-v3.0.1
git push origin app-v3.0.1

# 仅发布 NuGet 核心包（不构建安装包）
git tag pkg-v3.0.1
git push origin pkg-v3.0.1

# 全量发布（发证工具 + NuGet）
git tag v3.1.0
git push origin v3.1.0
```

| 发布产物 | 说明 |
| --- | --- |
| `UnderdogLicenseTools-<version>-android-arm64v8.apk` | Android arm64 安装包（优先使用 GitHub Secrets 固定签名密钥，未配置时回退至缓存 debug keystore） |
| `UnderdogLicenseTools-<version>-windows-x64.msix` | Windows x64 MSIX 安装包（CI 自签名） |
| `UnderdogLicenseTools-<version>-windows-x64.cer` | Windows 自签名证书（安装 MSIX 前需导入至「本地计算机 → 受信任人」） |
| `Underdog.LicenseCore` / `Underdog.LicenseClient` / `Underdog.LicenseSigning` | NuGet 包（`net8.0` / `net10.0` / `net11.0`） |

---

## 许可证

本项目基于 [Apache-2.0](LICENSE.txt) 协议开源。
