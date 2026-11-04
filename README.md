
项目来源 `gitee` 上的项目[license-tools](https://gitee.com/ShxLi/license-tools)

由于`license-tools` 没有在`github`上开源，所以我将其迁移到了`github`上

---

# 离线授权机制

![离线授权机制](readme.assets/离线授权机制.png)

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

旧版机器码有三类不稳定因素：

1. **取了易变硬件**：`Win32_VideoController` 取最后一张显卡、`Win32_NetworkAdapterConfiguration` 取第一个 `IPEnabled` 网卡。显卡驱动加载顺序、坞站、VPN、Hyper-V、随机 MAC 都会让结果变化。
2. **依赖 WMI 枚举顺序**：多显卡、多网卡、多 CPU 时没有排序，WMI 返回顺序变化就会得到不同结果。
3. **随机 AES Key**：旧版每次调用都生成新 Key/IV，即使硬件完全一样，机器码字符串也每次不同。

新版的处理：

- 默认只使用**重启后稳定**的硬件：主板 UUID、整机序列号、主板序列号、BIOS 序列号、CPU 序列号；
- 所有多实例值去重后**排序合并**；
- 过滤空值、`To be filled by O.E.M.`、`Default string`、全 0 UUID/MAC 等占位值；
- WMI 查询失败自动重试，单项失败不影响其他项；
- AES Key/IV 由硬件载荷确定性推导，**同一硬件 + 同一组合 = 完全相同的机器码**。

> AES Key 本来就随机器码一起下发，因此确定性推导不会降低原有安全强度。

## 服务端生成授权文件

1. 服务端使用 RSA 私钥对机器码进行签名，利用机器码中携带的 AES Key 对授权时间进行加密。
2. 服务端将机器码、签名、AES 加密后的授权时间拼接成授权文件。

```
License = MachineCode + Length(Sign) + Sign(MachineCode) + AES(time)
```

服务端不需要关心机器码是 v1 还是 v2，它只负责签名和加密时间。

## 客户端验证授权文件

1. 客户端读取授权文件，使用 RSA 公钥验证签名。
2. 签名通过后，客户端解密机器码载荷：
   - **v2 机器码**：读出机器码中记录的硬件编码和值，只重新采集这些硬件项并逐项比对；
   - **v1 旧机器码**：按旧算法重新拼接硬件信息并重建机器码进行比对（兼容已签发的旧授权）。
3. 硬件比对通过后，解密授权时间，判断当前系统时间是否在授权范围内，并更新最后一次校验时间。

# 机器码硬件项

| 编码 | 硬件项 | 默认 | 稳定性 | 说明 |
| --- | --- | --- | --- | --- |
| `UUID` | 主板 UUID | ✓ | 稳定 | SMBIOS 整机 UUID，推荐 |
| `SYS` | 整机序列号 | ✓ | 稳定 | `Win32_ComputerSystemProduct.IdentifyingNumber` |
| `BB` | 主板序列号 | ✓ | 稳定 | 占位值时改用厂商+型号 |
| `BIOS` | BIOS 序列号 | ✓ | 稳定 | 占位值时改用厂商+版本 |
| `CPU` | CPU 序列号 | ✓ | 稳定 | `ProcessorId`，多路 CPU 排序合并 |
| `MG` | Windows MachineGuid |  | 重装系统会变 | 唯一性好，适合 UUID/序列号缺失的机器 |
| `VOL` | 系统盘卷序列号 |  | 格式化/重装会变 | 使用 `GetVolumeInformation` 读取 |
| `DISK` | 系统盘硬盘序列号 |  | 换硬盘会变 | 自动定位 Windows 所在物理硬盘 |
| `MAC` | 物理网卡 MAC |  | 易变，不推荐 | 已过滤虚拟网卡，但坞站/USB 网卡仍会影响 |
| `GPU` | 显卡 PNP ID |  | 易变，不推荐 | 驱动重装、外接显卡、远程桌面都会影响 |
| `OS` | Windows 产品 ID |  | 重装系统会变 | `Win32_OperatingSystem` |

默认组合是 `UUID + SYS + BB + BIOS + CPU`，只使用重启后稳定的硬件。某台机器取不到其中某项时，该项会自动从机器码中省略，不会导致生成失败（至少需要采集到一项硬件）。

# 使用说明

![image-20230503101339459](readme.assets/image-20230503101339459.png)

解决方案共有三个项目

## LicenseClient

生成动态链接库，供客户机器使用，用于生成机器码和验证授权文件，在上位机软件中引用该库文件即可。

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

// 更新验证时间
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

客户申请授权时，在上位机软件中调用以下函数生成机器码，可保存到 txt 文件中发送给我们：

```c#
string GenSerialNo()
```

然后我们使用 LicenseGenerator 生成授权文件，发送给客户，放在指定的路径下。

### 验证授权

验证授权文件时，在上位机软件中调用：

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

## LicenseServer

生成动态链接库，自己使用，用于生成授权文件，不能提供给客户。

建议直接使用下面的应用程序，不用浪费时间再去开发。

## LicenseGenerator

生成和验证授权文件的桌面应用程序：

- 勾选参与机器码的硬件项，读取本机硬件并生成机器码；
- 根据机器码生成授权文件，设置授权时间；
- 打开授权文件时显示其中的机器码格式和参与硬件；
- “测试授权文件”会显示逐项硬件比对结果，方便定位“机器码不一致”的具体原因。

# 从 v1 迁移到 v2

- LicenseServer 不需要修改，仍然只负责对机器码签名和加密授权时间。
- LicenseClient 升级后会生成 v2 机器码；v1 旧授权仍然可以通过兼容路径校验。
- **旧版客户端 DLL 不认识 v2 机器码**。如果客户还在使用旧 DLL，需要先升级上位机中的 LicenseClient，再重新生成机器码和授权文件。
- 升级后同一台机器的机器码字符串会变化（格式变了），这是预期行为；硬件本身没有变化。
- 旧机器码本身的不稳定问题（如果已经发生）无法追溯修复；这类客户的旧授权可能本来就已经校验失败，需要重新签发。
- RSA 密钥生成/签名/验签已改用 .NET 内置实现（SHA-256 + PKCS#1 v1.5），与 `NETCore.Encrypt` 的签名结果完全一致。已经保存的 PEM 密钥文件和已经签发的授权文件都不需要更换，并且修复了旧实现偶发无法解析合法 PEM 私钥的问题。

# 存在问题

## 离线时间验证

离线授权的时间验证取决于机器的系统时间，系统时间是可以随意修改的，暂时没有很好的解决办法。

本系统将授权时间单独用 AES 加密，不作为签名内容，同时更新每次验证授权的时间（限制时间只能递增），使得客户端无法在授权过期后通过单纯更改系统时间来通过验证。

但 AES Key 随机器码一起下发，因此仍然可以通过 修改授权文件 + 修改系统时间 的方式通过验证。这是离线授权的固有限制，建议结合授权期限、定期换发授权等方式降低风险。

# 参考资料

设计思路 https://zhuanlan.zhihu.com/p/187585495

硬件信息获取 https://cloud.tencent.com/developer/article/1013187

RSA加解密、签名、验签 https://www.yesdotnet.com/archive/post/1621872135.html

AES加解密 https://learn.microsoft.com/zh-cn/dotnet/api/system.security.cryptography.aes?view=net-6.0
