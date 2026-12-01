
项目来源 `gitee` 上的项目[license-tools](https://gitee.com/ShxLi/license-tools)

由于`license-tools` 没有在`github`上开源，所以我将其迁移到了`github`上

> **项目状态**：`Underdog.LicenseGenerator`（WPF）已归档，不再开发；Windows / Android 统一使用 `Underdog.LicenseGenerator.Maui`。

---

# 仓库结构

- `src/`：所有项目源码（库、MAUI 签发工具、测试、`src/samples/` 示例）；
- `doc/`：设计说明、AI 交接文档、`.drawio` 源文件和截图素材（`doc/assets/`）；
- `src/Underdog.LicenseTools.slnx`：解决方案（slnx 格式，.NET 11 SDK）；
- `artifacts/`：本地构建产物（已在 `.gitignore` 中忽略）；
- `README.md`：本文件。

---

# 离线授权机制

![离线授权机制](doc/assets/离线授权机制.png)

> 结构示意图；最新可编辑版本见 [`离线授权机制.drawio`](doc/离线授权机制.drawio)。

## 客户端生成机器码

1. 客户端按选定的硬件项采集硬件信息，并做规范化（去空白、统一大写、过滤 `Default string` 等占位值）。
2. 客户端把“参与生成的硬件编码 + 对应硬件值”拼成自描述的明文载荷，再用 AES 加密。
3. 客户端把 AES Key、IV、密文长度和密文拼接成机器码。

```
HardwarePayload = UGL2 | RequiredMatchCount | Code1,Code2,... | Base64Url(Value1),Base64Url(Value2),...
MachineCode     = Base64( AES Key(32) + AES IV(16) + Length(int16) + AES(HardwarePayload) )
```

`MachineCode` 就是界面上的“机器序列号/机器码”，它会记录本次**实际参与生成**的硬件项，所以：

- 校验时不需要再传一次硬件选项；
- 以后修改默认硬件组合，不会让已经签发的旧机器码失效；
- 支持按客户选择不同硬件组合（例如有的客户只使用主板 UUID + CPU）。

### 机器码为什么是稳定的

常见的机器码不稳定因素：

1. **取了易变硬件**：例如取最后一张显卡、取第一个 `IPEnabled` 网卡。显卡驱动加载顺序、坞站、VPN、Hyper-V、随机 MAC 都会让结果变化。
2. **依赖 WMI 枚举顺序**：多显卡、多网卡、多 CPU 时没有排序，WMI 返回顺序变化就会得到不同结果。
3. **随机 AES Key**：每次调用都生成新 Key/IV，即使硬件完全一样，机器码字符串也每次不同。

当前实现的处理：

- 默认只使用**重启后稳定**的硬件：主板 UUID、整机序列号、主板序列号、BIOS 序列号、CPU 序列号；
- 所有多实例值去重后**排序合并**；
- 过滤空值、`To be filled by O.E.M.`、`Default string`、全 0 UUID/MAC 等占位值；
- WMI 查询失败自动重试，单项失败不影响其他项；
- AES Key/IV 由硬件载荷确定性推导，**同一硬件 + 同一组合 = 完全相同的机器码**。

> AES Key 本来就随机器码一起下发，因此确定性推导不会降低原有安全强度。

## 厂商签发授权文件

1. 签发工具（Windows WPF / Android MAUI）使用 RSA 私钥对机器码进行签名，利用机器码中携带的 AES Key 对授权时间进行加密。
2. 签发工具将机器码、签名、AES 加密后的授权时间拼接成授权文件。

```
License = MachineCode + Length(Sign) + Sign(MachineCode) + AES(time)
```

签发工具不需要重新采集硬件，签的是客户发来的机器码。界面可以解析机器码展示参与的硬件项，但签名逻辑本身不依赖硬件环境。

## 客户端验证授权文件

1. 客户端读取授权文件，使用 RSA 公钥验证签名。
2. 签名通过后，客户端解密机器码载荷，读出机器码中记录的硬件编码和值，只重新采集这些硬件项并逐项比对。
3. 硬件比对通过后，解密授权时间，判断当前系统时间是否在授权范围内，并更新最后一次校验时间。

# 机器码硬件项

| 编码 | 硬件项 | 默认 | 稳定性 | 说明 |
| --- | --- | --- | --- | --- |
| `UUID` | 主板 UUID | ✓ | 稳定 | SMBIOS 整机 UUID（Windows WMI / Linux DMI），推荐 |
| `SYS` | 整机序列号 | ✓ | 稳定 | Windows WMI / Linux DMI |
| `BB` | 主板序列号 | ✓ | 稳定 | Windows WMI / Linux DMI；占位值时改用厂商+型号 |
| `BIOS` | BIOS 序列号 | ✓ | 稳定 | Windows WMI / Linux DMI；占位值时改用厂商+版本 |
| `CPU` | CPU 序列号/签名 | ✓ | 稳定 | Windows ProcessorId / Linux `/proc/cpuinfo` 稳定签名 |
| `MG` | 系统安装标识 |  | 重装系统会变 | Windows MachineGuid / Linux machine-id |
| `VOL` | 系统盘卷标识 |  | 格式化/重装会变 | Windows 卷序列号 / Linux 根文件系统 UUID |
| `DISK` | 系统盘硬盘序列号 |  | 换硬盘会变 | Windows 物理硬盘 / Linux 根磁盘 |
| `MAC` | 物理网卡 MAC |  | 易变，不推荐 | 已过滤虚拟网卡，但坞站/USB 网卡仍会影响 |
| `GPU` | 显卡设备 ID |  | 易变，不推荐 | 驱动重装、外接显卡、远程桌面都会影响 |
| `OS` | 操作系统产品 ID |  | 重装系统会变 | Windows ProductId / Linux os-release |

Windows 默认组合是 `UUID + SYS + BB + BIOS + CPU`，只使用重启后稳定的硬件。Linux 默认组合是 **`MG + CPU + DISK`**，因为多数发行版的 DMI 字段（UUID/SYS/BB/BIOS）只有 root 可读。某台机器取不到其中某项时，该项会自动从机器码中省略，不会导致生成失败（至少需要采集到一项硬件）。

# 使用说明

## 历史 Windows WPF 界面（已归档）

> `Underdog.LicenseGenerator` 已归档，不再开发；下面截图仅作历史参考。当前 Windows 端请使用 MAUI 的 `net11.0-windows` 目标。

`Underdog.LicenseGenerator` 曾使用 WPF UI 4.3（Fluent Design）+ CommunityToolkit.Mvvm 8.4。

机器码页：

![机器码页](doc/assets/ui-machine-code.png)

授权文件页：

![授权文件页](doc/assets/ui-license.png)

深色主题：

![深色主题](doc/assets/ui-dark.png)

## MAUI 跨平台签发工具

新增 `Underdog.LicenseGenerator.Maui`，目标框架为 `net11.0-android` 和 `net11.0-windows10.0.19041.0`。Android 端用于在手机上签发授权文件：

- 应用显示名：`码上授权`（Windows 与 Android 一致；Android 使用 `@string/app_name`）；
- Windows 应用数据目录：`%LOCALAPPDATA%\Underdog\com.underdog.licensetools\Data`（旧版本的 `...\User Name\...` 目录会在启动时自动复制迁移）；
- 打开客户发来的机器码文件，或直接粘贴机器码；
- 密钥管理页：保存多条 `[名称 | 私钥 | 公钥]` 记录，可新增/编辑/删除，也可直接生成 RSA 密钥对；
- 授权文件页可以从密钥记录中“选择私钥”“选择公钥”或“选择密钥”；
- 首次打开 `private_key_pkcs8.pem` 后，私钥保存在应用私有数据目录，下次启动自动加载；
- 选择授权起始/终止时间，生成 `license.lic`；授权时间提供“一个月 / 三个月 / 半年 / 一年”快捷按钮（起始取今天或已选的未来起始，终止按周期推算）；
- 通过系统分享面板保存到文件、发送到微信/邮件；
- “测试授权”只校验签名和时间，并显示机器码中记录的硬件项；不校验手机与客户 Windows 硬件的匹配（手机不是目标机器）。

### 设置页：外观与备份

设置页（Flyout → 设置）：

- **外观**：跟随系统 / 浅色 / 深色，切换后立即生效并保存在应用私有目录的 `theme.txt`；
- **数据管理 → 备份与恢复**：进入 WebDAV 备份页。

备份与恢复页：

- 目录 URL 指向一个 WebDAV 目录（例如 `https://dav.example.com/backup/`），用户名/密码可留空（Basic Auth）；支持 http/https（Android 已允许明文流量）。
- **测试连接**：用 `PROPFIND` 探测目录和凭据是否可用。
- **备份到云端**：上传 `license-keys-{windows|android}-{yyyyMMdd-HHmmss}.json`，文件名体现来源平台和时间。
- **数据变化后自动备份**：开关打开后，每次保存/删除密钥记录都会自动上传一份备份。
- **刷新**：通过 `PROPFIND` 列出目录里的 `license-keys-*.json`（按时间倒序）；默认只显示最新 8 条，点“加载更多”继续显示，避免备份很多时页面被拉长。
- **恢复**：列表每一项都有“恢复”按钮，下载后**合并**到本机：
  - 同名且私钥/公钥完全相同：跳过，同一份备份重复恢复不会产生重复记录；
  - 同名但内容不同：自动改名为 `名称（恢复）`、`名称（恢复 2）`…，**不覆盖**本机已有记录；
  - 新名称：直接新增；
  - 只新增，不删除、不覆盖。
- 设置保存在应用私有目录的 `webdav.json`；密码为明文存储（与私钥同级别），建议使用权限受限的 WebDAV 账号。
- 备份文件包含私钥，请只在可信服务器上保存；WebDAV 服务需支持 `MKCOL` / `PUT` / `PROPFIND` / `GET`。

![MAUI Android 授权页](doc/assets/ui-maui-android.png)

![MAUI Android 授权码区域](doc/assets/ui-maui-android-bottom.png)

密钥管理页：

![MAUI Android 密钥管理](doc/assets/ui-maui-keys.png)

Windows 端（MAUI）：

![MAUI Windows 授权页](doc/assets/ui-maui-win-license.png)

Windows 端统一使用 MAUI 的 Windows 目标；MAUI 也实现了签发页和机器码页（读取本机硬件）。当前私钥和密钥记录中的私钥都直接放在手机应用数据目录，属于临时方案；正式使用前应改为加密私钥 + Android Keystore/生物识别。AndroidManifest 已设置 `allowBackup=false`。

> 注意：Android 的 **Debug APK 使用 Fast Deployment**，单独 `adb install` 会报 `No assemblies found ... Fast Deployment`。需要独立安装/分发时，请使用 `Release` 或显式嵌入程序集构建。

## 解决方案项目

解决方案包含以下项目：

- `Underdog.LicenseCore`：跨平台核心（机器码格式、AES、RSA、授权文件解析），不依赖 Windows；多目标 `net8.0;net10.0;net11.0`；
- `Underdog.LicenseClient`：客户端库（Windows / Linux），负责硬件采集和授权验证；多目标 `net8.0;net10.0;net11.0`，可被 net8.0 / net10.0 项目引用；
- `Underdog.LicenseSigning`：签名库，负责 RSA 签名和授权时间加密；多目标 `net8.0;net10.0;net11.0`；
- `Underdog.LicenseGenerator.Maui`：MAUI 跨平台签发工具（Android + Windows，`net11.0-android` / `net11.0-windows10.0.19041.0`）；
- `src/samples/Underdog.LicenseClient.Avalonia`：Avalonia linux-x64 示例（生成 machine-code.txt）；
- `Underdog.LicenseClient.Tests`：xUnit 测试（`net11.0`）。

> 已归档：`src/Underdog.LicenseGenerator`（WPF，不参与解决方案构建，仅保留源码）。

## LicenseClient

生成动态链接库，供客户机器使用（Windows / Linux），用于生成机器码和验证授权文件，在上位机软件中引用该库文件即可。

> 旧的 `ComputerHelper` 已移除。需要读取硬件信息时，请使用 `LicenseClient.GetMachineInfo(...)` 或 `HardwareCollector`。

### 主要 API

```c#
// 使用默认硬件组合生成机器码（UUID/SYS/BB/BIOS/CPU）
string GenSerialNo()

// 使用指定硬件组合生成机器码
string GenSerialNo(HardwareOptions options)

// 读取本机硬件，用于界面展示和排查
IReadOnlyList<HardwareComponentValue> GetMachineInfo(HardwareOptions? options = null)

// 解码机器码，查看参与了哪些硬件，以及每项的值
SerialNoDetail? GetSerialNoDetail(string serialNo)

// 验证授权，返回 bool
bool VerifyLicense(string license, string publicKey)

// 验证授权并返回详细结果（签名、逐项硬件比对、时间）
LicenseVerificationResult VerifyLicenseDetail(string license, string publicKey)

// 验证 + 更新授权文件和独立状态文件（推荐，失败即拒绝）
LicenseVerificationResult VerifyAndUpdate(
    string license, string publicKey, string licensePath, string? statePath = null)

// 只更新验证时间（底层方法；VerifyAndUpdate 内部会调用）
bool UpdateVerifyTime(string license, string path)
```

### 使用示例

```c#
using Underdog.LicenseClient;

// 1. 默认组合
string serialNo = LicenseClient.GenSerialNo();

// 2. 自定义组合：只使用主板 UUID + CPU
var options = new HardwareOptions
{
    Components = HardwareComponent.SystemUuid | HardwareComponent.Cpu,
    RequiredMatchCount = 0, // 0 = 要求全部一致
};
string customSerialNo = LicenseClient.GenSerialNo(options);

// 3. 读取本机硬件，确认哪些项可用
var all = LicenseClient.GetMachineInfo(new HardwareOptions
{
    Components = HardwareComponent.All,
});
foreach (var item in all)
{
    Console.WriteLine($"[{item.Code}] {item.DisplayName} = {item.Value ?? item.Error}");
}

// 4. 查看机器码里记录了哪些硬件
var detail = LicenseClient.GetSerialNoDetail(customSerialNo);
Console.WriteLine(detail?.ToDisplayString());

// 5. 验证授权并定位失败原因
var result = LicenseClient.VerifyLicenseDetail(license, publicKey);
if (!result.IsValid)
{
    Console.WriteLine(result.ToDisplayString()); // 会列出哪一项硬件不匹配
}
```

### 申请授权

客户申请授权时，在上位机软件中调用 `GenSerialNo()` 生成机器码，可保存到 txt 文件中发送给我们。然后使用 LicenseGenerator 生成授权文件，发送给客户，放在指定的路径下。

### 验证授权

```c#
bool VerifyLicense(string license, string publicKey)
bool UpdateVerifyTime(string license, string path)
```

`VerifyLicense` 只做校验；`UpdateVerifyTime` 会更新时间并写回文件。建议在授权有效时调用 `UpdateVerifyTime`，以限制通过回拨系统时间重复使用旧授权。

### 匹配要求（可选）

`HardwareOptions.RequiredMatchCount` 控制校验时要求匹配的硬件项数量：

- `0`（默认）：要求全部一致，绑定最严格；
- `N > 0`：至少匹配 N 项即通过，适合硬件项偶尔缺失的现场环境，但会降低绑定强度。

该值会写入机器码并受 RSA 签名保护，校验时按机器码记录的值执行，不需要客户端再配置。

## LicenseSigning

签名库，厂商自己使用，用于生成授权文件，不能提供给客户。它不是网络服务，原名为 `Underdog.LicenseServer`。

建议直接使用下面的桌面应用程序，不用浪费时间再去开发。

## LicenseGenerator（WPF，已归档）

> 已归档，不再开发。以下功能仅作历史参考；当前统一使用 `Underdog.LicenseGenerator.Maui`。

- 左侧导航分为“机器码 / 授权文件 / 关于”；
- 机器码页：勾选参与机器码的硬件、读取本机硬件、生成/导入/复制机器码；
- 授权文件页：加载目标机器码、生成/打开 RSA 密钥、设置授权时间、生成/打开/测试授权文件；
- “测试授权”会显示逐项硬件比对结果，方便定位“机器码不一致”的具体原因；
- 支持浅色/深色主题切换。

## LicenseGenerator.Maui

- `net11.0-android`：手机端授权签发；不采集 Windows 硬件；
- `net11.0-windows10.0.19041.0`：Windows 端签发页 + 机器码页（读取本机硬件）；
- 密钥管理页：保存多条 `[名称 | 私钥 | 公钥]` 记录，可新增/编辑/删除，也可直接生成 RSA 密钥对；
- 授权文件页：从已保存密钥记录中“选择私钥”“选择公钥”或“选择密钥”；
- 共享 `Underdog.LicenseCore` / `Underdog.LicenseSigning` 的签名和解析逻辑，不依赖已归档的 WPF 项目；
- 私钥首次加载后保存在应用私有数据目录，后续启动自动加载。

## Linux / Avalonia（linux-x64）

`Underdog.LicenseClient` 现在同时支持 Windows 和 Linux。Linux 默认使用：

- `/etc/machine-id`（MG）
- `/proc/cpuinfo` 的 CPU 稳定签名（CPU）
- 根磁盘序列号（DISK）

`GenSerialNo()` 在 Linux 上自动使用 `HardwareOptions.LinuxDefault`；`VerifyLicenseDetail()` 也会使用 Linux 硬件 provider，不再返回“仅支持 Windows”。

Linux 上可选的硬件来源：

| 编码 | Linux 来源 | 说明 |
| --- | --- | --- |
| `UUID` | `/sys/class/dmi/id/product_uuid` | 部分发行版仅 root 可读 |
| `SYS` | `/sys/class/dmi/id/product_serial` | 部分发行版仅 root 可读 |
| `BB` | `/sys/class/dmi/id/board_serial` | 部分发行版仅 root 可读 |
| `BIOS` | `/sys/class/dmi/id/bios_version` + `bios_vendor` | Linux 无独立 BIOS Serial |
| `MG` | `/etc/machine-id` | 重装系统会变；克隆 VM 可能重复 |
| `VOL` | 根文件系统 UUID | 通过 `/dev/disk/by-uuid` 解析 |
| `DISK` | `/sys/block/<根磁盘>/serial` | 自动解析 NVMe/SATA/mmcblk/LVM |
| `MAC` | `/sys/class/net/*/address` | 会过滤虚拟网卡；Wi-Fi MAC 可能随机化 |
| `OS` | `/etc/os-release` | 重装/升级会变 |

> 容器/云主机/VirtualBox 等虚拟化环境里的 machine-id、磁盘序列号可能是克隆的，机器码不一定能区分实例；这类环境建议使用额外的业务 ID 或云端激活。

Avalonia 示例在 `src/samples/Underdog.LicenseClient.Avalonia`：

```powershell
# Windows / Linux 桌面运行
dotnet run --project src\samples\Underdog.LicenseClient.Avalonia

# Linux x64 自包含发布
dotnet publish src\samples\Underdog.LicenseClient.Avalonia -c Release -r linux-x64 --self-contained true

# 无桌面 Linux / CI：直接生成 machine-code.txt
./Underdog.LicenseClient.Avalonia --generate machine-code.txt
```

真实 Linux 项目可以安装 NuGet 包：

```powershell
dotnet pack src\Underdog.LicenseClient -c Release -o artifacts\packages
dotnet add package Underdog.LicenseClient -v 2.0.0 -s artifacts\packages
```

> Linux 机器码和 Windows 机器码绑定的是不同平台的硬件值，双系统需要分别生成、分别签发；签发端（WPF/MAUI）不需要修改。

# 版本与兼容性

- 当前版本为 **2.0.0**，移除了 v1 兼容路径和旧的 `ComputerHelper`。
- 整体目标框架升级到 **.NET 11**（`global.json` 固定 `11.0.100`）；解决方案改用 `slnx` 格式，MAUI 目标为 `net11.0-android` / `net11.0-windows10.0.19041.0`（Android 最低 API 24）。
- `Underdog.LicenseCore` / `Underdog.LicenseClient` / `Underdog.LicenseSigning` 多目标 `net8.0;net10.0;net11.0`；`Underdog.LicenseClient` 的 NuGet 包同时提供 `lib/net8.0`、`lib/net10.0`、`lib/net11.0`，net8.0 / net10.0 上位机可直接引用。
- 新增 Linux x64 硬件采集和授权校验；`Underdog.LicenseClient` 可在 Avalonia Linux 应用中直接生成机器码。
- 机器码格式为 `UGL2`，本文档描述的即当前格式。
- **旧版 v1 机器码不再支持校验**。旧版授权需要重新生成机器码并重新签发；LicenseClient 不再包含 v1 兼容路径。
- 当前格式的授权文件使用 RSA `SHA-256 + PKCS#1 v1.5` 签名，与 `NETCore.Encrypt.RSASign` 的签名结果一致；已经保存的 PEM 密钥文件和已经签发的当前格式授权文件不需要更换。
- RSA 密钥生成、签名和验签使用 .NET 内置实现，修复了旧实现偶发无法解析合法 PKCS#8 私钥的问题。

# 开发与测试

```powershell
# 构建
dotnet build src\Underdog.LicenseTools.slnx

# 测试（当前 27 个）
dotnet test src\Underdog.LicenseTools.slnx

# Avalonia 示例（Windows/Linux 桌面）
dotnet run --project src\samples\Underdog.LicenseClient.Avalonia

# Linux x64 自包含发布
dotnet publish src\samples\Underdog.LicenseClient.Avalonia -c Release -r linux-x64 --self-contained true

# 无桌面 Linux / CI：直接生成 machine-code.txt
./Underdog.LicenseClient.Avalonia --generate machine-code.txt

# Android Release APK（独立安装/分发）
dotnet publish src\Underdog.LicenseGenerator.Maui\Underdog.LicenseGenerator.Maui.csproj -f net11.0-android -c Release

# 复制为交付文件名（artifacts/ 已在 .gitignore 中忽略）
Copy-Item src\Underdog.LicenseGenerator.Maui\bin\Release\net11.0-android\publish\com.underdog.licensetools-Signed.apk artifacts\udlg-2.0.0.apk

# 安装到模拟器/手机（不要用 Debug fast-deploy APK）
adb install --no-incremental -r artifacts\udlg-2.0.0.apk
```

Android 构建需要 .NET 11 MAUI Android 工作负载、JDK 17 和 Android SDK API 36。当前 APK 使用调试签名，适合内部分发；上架应用商店前请配置正式 keystore。测试覆盖机器码确定性、硬件组合、v1 载荷拒绝、RSA 签名兼容、授权往返、容错匹配、授权过期/未开始、核心签名/时间校验、VerifyAndUpdate 状态更新和回拨拒绝、Linux 硬件 provider、真实 Windows/Linux 硬件生成与校验等。

## 自动发布（GitHub Actions）

推 `v*` tag 即触发 `.github/workflows/release.yml`：先跑单元测试，再并行构建 Android / Windows 安装包并创建 GitHub Release，Release 创建完成后自动通过 NuGet Trusted Publishing（OIDC）将 `Underdog.LicenseCore` 与 `Underdog.LicenseClient` 发布到 NuGet.org（版本号与 tag 一致）。

```powershell
git tag v2.0.1
git push origin v2.0.1
```

产物命名统一为 `UnderdogLicenseTools-<version>-<platform>-<arch>.<ext>`（Release 页面可下载）：

| 文件 / 包 | 说明 |
| --- | --- |
| `UnderdogLicenseTools-<version>-android-arm64v8.apk` | Android arm64 安装包（debug 签名，已缓存 keystore 保证覆盖安装） |
| `UnderdogLicenseTools-<version>-windows-x64.msix` | Windows x64 MSIX 安装包（CI 自签名） |
| `UnderdogLicenseTools-<version>-windows-x64.cer` | Windows 自签名证书（安装 MSIX 前需先导入） |
| `Underdog.LicenseCore` / `Underdog.LicenseClient` | NuGet 包（支持 `net8.0` / `net10.0` / `net11.0`，自动推送到 NuGet.org） |

也可以在 GitHub Actions 页面手动执行 `Run workflow`（仅生成 workflow artifact，不创建 Release）。

### 安装 Windows MSIX（自签名）

1. 下载 `UnderdogLicenseTools-<version>-windows-x64.cer` 和 `UnderdogLicenseTools-<version>-windows-x64.msix`
2. 双击 `.cer` → 安装证书 → **本地计算机** → **受信任人（Trusted People）** → 导入
3. 双击 `.msix` 安装

> 自签名证书每次 CI 运行都会重新生成，更换证书后需重新导入一次；正式分发建议替换为受信任的代码签名证书。

# 存在问题

## 手机端私钥

当前 Android 端按临时方案把私钥保存在应用私有数据目录，允许用户直接打开 PEM 文件，或把私钥放到 `Resources/Raw` 随 APK 打包。这样手机丢失、APK 泄露或被备份都可能泄露私钥。

正式使用前建议：

- 使用密码加密的 PKCS#8 私钥；
- 私钥放入 Android Keystore / `SecureStorage`，并加指纹或设备锁；
- 禁止云备份（已设置 `allowBackup=false`）；
- 专机专用，并准备密钥轮换/重新签发方案。

## 离线时间验证

离线授权的时间验证取决于机器的系统时间，系统时间是可以随意修改的，暂时没有很好的解决办法。

本系统将授权时间单独用 AES 加密，不作为签名内容，同时更新每次验证授权的时间（限制时间只能递增），使得客户端无法在授权过期后通过单纯更改系统时间来通过验证。

推荐使用 `LicenseClient.VerifyAndUpdate(...)`：它在验证成功后更新授权文件和一个独立的 `last` 状态文件；任一步写入失败都会返回无效结果。这样能防普通用户直接回拨时间和只恢复授权文件；但仍无法防同时备份/恢复两个状态文件、提取 AES Key 修改时间，或 patch 验证代码。

但 AES Key 随机器码一起下发，因此仍然可以通过 修改授权文件 + 修改系统时间 的方式通过验证。这是离线授权的固有限制，建议结合授权期限、定期换发授权等方式降低风险。

# 参考资料

设计思路 https://zhuanlan.zhihu.com/p/187585495

硬件信息获取 https://cloud.tencent.com/developer/article/1013187

RSA加解密、签名、验签 https://www.yesdotnet.com/archive/post/1621872135.html

AES加解密 https://learn.microsoft.com/zh-cn/dotnet/api/system.security.cryptography.aes?view=net-6.0
