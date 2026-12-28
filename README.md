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
- **跨平台签发工具「码上授权」（.NET MAUI）**：同时支持 Windows 与 Android，内置产品方案与客户档案、密钥管理、单条/多行/Excel 批量签发、签发台账与安全批量续期、独立授权校验工具、深浅主题及 WebDAV v2 加密云备份合并恢复。

---

## 仓库结构

| 路径 | 目标框架 | 职责说明 | 是否分发给客户 |
| --- | --- | --- | --- |
| `src/Underdog.LicenseCore` | `net8.0;net10.0;net11.0` | 跨平台核心库：`UGM3` 机器码编解码、`UGL3` 载荷解析与 RSA-SHA256 验签、跨端硬件比对（无平台依赖） | 是 |
| `src/Underdog.LicenseClient` | `net8.0;net10.0;net11.0` | 客户端集成库：Windows / Linux 硬件采集、本机授权校验、`VerifyAndTrack` 防回拨高水位维护 | 是 |
| `src/Underdog.LicenseSigning` | `net8.0;net10.0;net11.0` | 厂商侧签发库：RSA 密钥对生成、签发 `UGL3` 授权码、解析授权载荷 | **否（仅厂商侧使用）** |
| `src/Underdog.LicenseGenerator.Core` | `net11.0` | 发证工具核心库：SQLite 本地加密工作区、产品方案与客户档案、参数规则引擎、CSV/Excel 批量导入、安全批量续期、多形态交付打包与 WebDAV v2 加密同步 | **否（仅厂商侧使用）** |
| `src/Underdog.LicenseGenerator.Maui` | `net11.0-windows10.0.19041.0`<br>`net11.0-android` | 跨平台发证工具「码上授权」：Windows 桌面端与 Android 移动端发证工作台、签发台账、客户与方案、密钥管理、辅助工具与 WebDAV 备份 | **否（仅厂商侧使用）** |
| `src/samples/Underdog.LicenseClient.Avalonia` | `net11.0` | Avalonia 桌面/CLI 示例（Windows / Linux x64 采码与验签演示） | 示例项目 |
| `src/Underdog.LicenseClient.Tests` | `net11.0` | 协议层 xUnit 单元测试（机器码、跨端比对、签发/验签、高水位回拨、Linux 硬件与容器前缀采集） | 仅开发测试 |
| `src/Underdog.LicenseGenerator.Tests` | `net11.0` | 工作区层 xUnit 单元测试（加密存储与迁移、方案与参数校验、表格批量导入、安全批量续期、交付打包与 WebDAV v2 合并） | 仅开发测试 |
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

`Underdog.LicenseGenerator.Maui`（搭配核心层 `Underdog.LicenseGenerator.Core`）为厂商提供面向多产品、多客户与批量交付的桌面端（Windows）与移动端（Android）离线发证工作台：

- **授权签发**：
  - 顶部统一选择**产品方案与客户档案**（重启自动记忆上次方案与密钥、支持快速新建客户与「开始下一单」防串单重置；选定方案/客户后直接生效，切回自由/手动模式才展开手填框）；
  - 严格遵守产品方案边界：仅展示方案已启用的授权场景（单场景自动锁定），并按方案策略锁定授权类型（`不限 / 仅限正式 / 仅限试用`）及永久档位；
  - 支持单条、多行文本（含 `设备编号,机器码`、行号定位与一键去重）以及 **CSV / Excel (`.xlsx`) 批量表格导入与列映射**（自动匹配/保存列映射至产品方案、跳过空码与重复行、预览阶段实时展示最终合并参数并逐行校验）；
  - 支持结构化扩展参数表单与纯文本双向切换（自动按场景合并客户级默认参数，强校验整数/下拉选项/字母数字标识/禁用值/必填项，必填项已映射表格列时自动放行）；
  - 仅列含私钥的签发密钥（临时导入或手改私钥自动同步派生公钥防错配）；签发后自动记入台账（可选「仅测试签发不记台账」）；
  - **多形态规范交付**：Windows 原生「另存为」与智能命名（`客户_产品_场景_日期`），支持 **合并 `.lic` / 分设备打包 `.zip`（含 `manifest.csv`）/ Excel 对照表 `.xlsx`**，并支持一键自校验本单结果；Android 端支持系统分享与硬件因子明细查看。
- **签发台账**：
  - 提供「签发流水」与「按设备查看」双视图，支持按关键词、产品、客户及到期状态（`即将到期 / 已过期 / 永久`，计数随当前筛选实时对齐）检索；
  - 支持免重签复制/重导历史授权码、「同客户签新机」（重置默认 1 年有效期且不拷贝旧设备单机参数）；
  - 支持单台与**安全批量续期**（强校验同产品 + 同场景、拦截永久授权；多台续期时每台独立保留原客户、原专属参数，并按各自原到期日独立顺延）。
- **客户与方案**：
  - 客户档案集中维护联系人、备注与客户级默认扩展参数（常用字段标注来源方案与场景），并支持一键跳转「查看台账」定向筛选该客户记录；
  - 产品方案绑定产品标识、默认签发密钥、显式勾选启用场景、各场景授权类型策略与参数规则（按单机/服务端/设备端提供对应快捷参数模板），支持查看/删除已保存的表格列映射，以及便携 JSON 导入/导出（不含私钥，跨机导入按公钥指纹自动回绑本机密钥）。
- **密钥管理**：统一本地加密 SQLite 密钥库，支持一键生成 2048 位 RSA 密钥对、导入密钥文件、从私钥生成公钥、保存前语法与公私钥配对校验、公钥指纹展示（首次升级自动无损迁移旧版 `keys.json` 与孤立密钥文件）。
- **辅助工具**（独立于签发表单，不覆盖正在编辑的签发单）：
  - **授权校验与反解**（全端）：打开或粘贴外部授权码，默认自动匹配本机密钥库公钥验签并可选对照目标机器码，经二次确认后才带入签发页；
  - **本机机器码**（Windows）：独立采集本机硬件、自定义硬件组合与容错规则、生成/解析机器码，并支持一键带入签发页。
- **设置与 WebDAV v2 加密同步**：
  - 集成外观主题（跟随系统 / 浅色 / 深色）、**应用内检查更新与升级**（优先拉取 GitHub Release `update-manifest.json`，旧版本自动回退 GitHub API；支持可选加速前缀与失效直连回退、SHA-256 校验、启动 24 小时节流静默提醒及 Windows MSIX / Android APK 唤起安装）以及 WebDAV 备份入口（Android 端同时提供「授权校验与反解」入口）；
  - WebDAV 采用 **v2 全量工作区备份**（`license-workspace-{windows|android}-{yyyyMMdd-HHmmss}.v2.json`，覆盖密钥 + 产品方案 + 客户档案 + 可选签发台账），支持 **PBKDF2-SHA256 + AES-256-GCM 端到端口令加密**、云端保留份数自动清理与手动删除，以及跨端**无损合并恢复**（向下兼容旧版 v1 `license-keys-*.json`）。

> **安全说明**：本机工作区存储于应用私有目录（Windows 为 `%LOCALAPPDATA%\Underdog\com.underdog.licensetools\Data\license_workspace.db`，Android 已设置 `allowBackup=false`），私钥、WebDAV 密码与备份加密口令均通过平台安全机制透明加密（Windows DPAPI `CurrentUser` / Android Keystore + AES-256-GCM）。云端同步建议开启 WebDAV v2 口令加密并托管于受控可信服务器。

---

## 开发、测试与发布

### 环境要求

- .NET 11 SDK（见 [`global.json`](global.json)，固定 `11.0.100`）；
- 构建 MAUI 应用需安装对应工作负载（`maui-windows` / `maui-android`），Android 需 JDK 17 与 Android SDK。

### 常用命令

```powershell
# 构建解决方案
dotnet build src\Underdog.LicenseTools.slnx

# 运行单元测试（协议核心 + 工作区服务）
dotnet test src\Underdog.LicenseClient.Tests\Underdog.LicenseClient.Tests.csproj
dotnet test src\Underdog.LicenseGenerator.Tests\Underdog.LicenseGenerator.Tests.csproj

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
| `UnderdogLicenseTools-<version>-windows-x64.msix` | Windows x64 MSIX 安装包（优先使用 GitHub Secrets `WINDOWS_CERT_BASE64` / `WINDOWS_CERT_PASSWORD` 固定自签名证书，未配置时回退至临时自签名） |
| `UnderdogLicenseTools-<version>-windows-x64.cer` | Windows 自签名证书（配置固定证书后，每台电脑仅首次安装需导入至「本地计算机 → 受信任人」，后续版本可直接覆盖升级） |
| `update-manifest.json` / `SHA256SUMS.txt` | 应用内更新清单（含版本号、更新说明、双端产物信息与 SHA-256）及全部产物校验和 |
| `Underdog.LicenseCore` / `Underdog.LicenseClient` / `Underdog.LicenseSigning` | NuGet 包（`net8.0` / `net10.0` / `net11.0`） |

---

## 许可证

本项目基于 [Apache-2.0](LICENSE.txt) 协议开源。
