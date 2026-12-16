# Underdog.LicenseSigning

厂商侧 .NET 离线授权签发库（v3），支持 `net8.0`、`net10.0`、`net11.0`，用于生成 RSA 密钥对、签发 `UGL3` 全载荷 RSA-SHA256 授权码以及解析授权载荷。

> **安全提示**：本库仅用于**厂商服务端或内部发证工具**。请勿将本包或 RSA 私钥分发给客户；客户侧程序只需引用 `Underdog.LicenseClient` 或 `Underdog.LicenseCore`。

## 主要 API

```csharp
// 生成 RSA 密钥对（SubjectPublicKeyInfo 公钥 PEM + PKCS#8 私钥 PEM）
(string publicPem, string privatePem) GenerateKeyPair(int keySize = 2048);

// 签发 UGL3 全载荷 RSA-SHA256 授权码（参数无效时抛出异常）
string IssueLicense(LicenseIssueRequest request, string privateKeyPem);

// 尝试签发 UGL3 授权码（不抛异常，适合 UI / 批量发证调用）
bool TryIssueLicense(
    LicenseIssueRequest request,
    string privateKeyPem,
    out string? licenseToken,
    out string? error);

// 解析 UGL3 授权载荷（不验签，便于发证工具加载编辑）
LicensePayload? ParseLicense(string? licenseToken);
```

## 快速示例

```csharp
using Underdog.LicenseClient;
using Underdog.LicenseSigning;

// 1. 厂商初始化生成一次密钥对（私钥妥善保管，公钥嵌入客户端）
var (publicPem, privatePem) = LicenseSigner.GenerateKeyPair();

// 2. 根据客户提交的 UGM3 机器码签发授权
var token = LicenseSigner.IssueLicense(new LicenseIssueRequest
{
    MachineCode = customerMachineCode,
    Product = "MyApp",
    Scope = LicenseScopes.Standalone,
    Type = LicenseTypes.Official,
    StartTime = DateTimeOffset.UtcNow,
    EndTime = DateTimeOffset.UtcNow.AddYears(1),
    WarnDays = 15,
    Customer = "Acme Corp",
    Claims = new Dictionary<string, string>
    {
        ["edition"] = "pro",
    },
}, privatePem);
```

完整协议说明、C/S 架构集成与跨平台发证工具使用说明请参见仓库根目录 [README.md](https://github.com/HFMS-LHB/Underdog.LicenseTools/blob/main/README.md)。
