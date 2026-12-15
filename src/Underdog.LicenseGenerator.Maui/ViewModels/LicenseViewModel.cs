using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Maui.Models;
using Underdog.LicenseGenerator.Maui.Services;
using Underdog.LicenseSigning;

using Signer = Underdog.LicenseSigning.LicenseSigner;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public partial class LicenseViewModel : ViewModelBase
{
    private const string PrivateKeyFileName = "private_key_pkcs8.pem";
    private const string PublicKeyFileName = "public_key.pem";
    private const string LicenseFileName = "license.lic";

    private readonly IFileService _files;
    private readonly IKeyStore _keyStore;
    private bool _initialized;

    public LicenseViewModel(IFileService files, IKeyStore keyStore, LicenseWorkspace workspace)
    {
        _files = files;
        _keyStore = keyStore;
        Workspace = workspace;
        Workspace.PropertyChanged += OnWorkspacePropertyChanged;
        MachineCodeSummary = "尚未加载机器码（支持单条或多行批量粘贴 UGM3 机器码）。";
    }

    public LicenseWorkspace Workspace { get; }

    public ObservableCollection<KeyRecord> KeyRecords { get; } = new();

    public string[] ScopeOptions { get; } =
    [
        LicenseScopes.Standalone,
        LicenseScopes.Server,
        LicenseScopes.Device,
    ];

    public string[] LicenseTypeOptions { get; } =
    [
        LicenseTypes.Trial,
        LicenseTypes.Official,
    ];

    [ObservableProperty]
    public partial KeyRecord? SelectedKeyRecord { get; set; }

    [ObservableProperty]
    public partial string MachineCodeSummary { get; set; }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LicenseWorkspace.SerialNo))
        {
            UpdateMachineCodeSummary(Workspace.SerialNo);
        }
    }

    private void UpdateMachineCodeSummary(string serialNo)
    {
        var lines = SplitNonEmptyLines(serialNo);
        if (lines.Count == 0)
        {
            MachineCodeSummary = "尚未加载机器码（支持单条或多行批量粘贴 UGM3 机器码）。";
            return;
        }

        if (lines.Count == 1)
        {
            var detail = LicenseCore.GetSerialNoDetail(lines[0]);
            MachineCodeSummary = detail == null
                ? "机器码格式无法识别（需要 v3 的 UGM3. 格式）。"
                : $"参与硬件 {detail.Components.Count} 项（{detail.MatchRequirementText}）：{detail.ComponentSummary}";
            return;
        }

        var validCount = lines.Count(line => LicenseCore.GetSerialNoDetail(line) != null);
        MachineCodeSummary = validCount == lines.Count
            ? $"批量模式：已识别 {validCount} 台有效 UGM3 机器码，将一次性批量签发。"
            : $"批量模式：共 {lines.Count} 行，其中 {validCount} 行有效、{lines.Count - validCount} 行格式无效。";
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            var privateKey = await _files.ReadAppDataTextAsync(PrivateKeyFileName)
                ?? await _files.ReadAppPackageTextAsync(PrivateKeyFileName);

            if (!string.IsNullOrWhiteSpace(privateKey))
            {
                Workspace.PrivateKey = privateKey.Trim();
                await _files.SaveAppDataTextAsync(PrivateKeyFileName, Workspace.PrivateKey);
                SetStatus("已从本机加载私钥。", StatusKind.Info);
            }

            var publicKey = await _files.ReadAppDataTextAsync(PublicKeyFileName)
                ?? await _files.ReadAppPackageTextAsync(PublicKeyFileName);

            if (!string.IsNullOrWhiteSpace(publicKey))
            {
                Workspace.PublicKey = publicKey.Trim();
            }

            UpdateMachineCodeSummary(Workspace.SerialNo);
        }
        catch (Exception ex)
        {
            SetStatus("初始化失败：" + ex.Message, StatusKind.Error);
        }
    }

    public async Task RefreshKeyRecordsAsync()
    {
        try
        {
            var selectedId = SelectedKeyRecord?.Id;
            var records = await _keyStore.LoadAsync();

            KeyRecords.Clear();
            foreach (var record in records)
            {
                KeyRecords.Add(record);
            }

            SelectedKeyRecord = selectedId.HasValue
                ? KeyRecords.FirstOrDefault(record => record.Id == selectedId.Value)
                : KeyRecords.FirstOrDefault();
        }
        catch (Exception ex)
        {
            SetStatus("加载密钥记录失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private void ApplyTemplate(string? template)
    {
        switch (template)
        {
            case "standalone":
                Workspace.Product = string.Empty;
                Workspace.Scope = LicenseScopes.Standalone;
                Workspace.LicenseType = LicenseTypes.Official;
                Workspace.WarnDays = 15;
                Workspace.ClaimsText = string.Empty;
                SetStatus("已切换为「单机通用」模板。", StatusKind.Info);
                break;

            case "yk-server":
                Workspace.Product = "ykPassportSys";
                Workspace.Scope = LicenseScopes.Server;
                Workspace.LicenseType = LicenseTypes.Trial;
                Workspace.IsPermanent = false;
                Workspace.WarnDays = 15;
                Workspace.ClaimsText = "maxDevices=0";
                SetStatus("已切换为「证照柜-服务端」模板（maxDevices=0 表示不限设备数）。", StatusKind.Info);
                break;

            case "yk-device":
                Workspace.Product = "ykPassportSys";
                Workspace.Scope = LicenseScopes.Device;
                Workspace.LicenseType = LicenseTypes.Trial;
                Workspace.IsPermanent = false;
                Workspace.WarnDays = 15;
                Workspace.ClaimsText = "deviceModel=";
                SetStatus("已切换为「证照柜-设备」模板。", StatusKind.Info);
                break;
        }
    }

    [RelayCommand]
    private void ApplyPrivateKey()
        => ApplyKey(includePrivate: true, includePublic: false);

    [RelayCommand]
    private void ApplyPublicKey()
        => ApplyKey(includePrivate: false, includePublic: true);

    [RelayCommand]
    private void ApplyBothKeys()
        => ApplyKey(includePrivate: true, includePublic: true);

    private void ApplyKey(bool includePrivate, bool includePublic)
    {
        var record = SelectedKeyRecord;
        if (record == null)
        {
            SetStatus("请先在“密钥管理”页添加并选择密钥记录。", StatusKind.Warning);
            return;
        }

        var applied = new List<string>();
        var missing = new List<string>();

        if (includePrivate)
        {
            if (!string.IsNullOrWhiteSpace(record.PrivateKey))
            {
                Workspace.PrivateKey = record.PrivateKey.Trim();
                applied.Add("私钥");
            }
            else
            {
                missing.Add("私钥");
            }
        }

        if (includePublic)
        {
            if (!string.IsNullOrWhiteSpace(record.PublicKey))
            {
                Workspace.PublicKey = record.PublicKey.Trim();
                applied.Add("公钥");
            }
            else
            {
                missing.Add("公钥");
            }
        }

        if (applied.Count == 0)
        {
            SetStatus($"所选记录没有{string.Join("或", missing)}。", StatusKind.Warning);
            return;
        }

        var message = $"已从“{record.Name}”应用 {string.Join("、", applied)}。";
        if (missing.Count > 0)
        {
            message += " 缺少：" + string.Join("、", missing) + "。";
        }

        SetStatus(message, missing.Count > 0 ? StatusKind.Warning : StatusKind.Success);
    }

    [RelayCommand]
    private async Task OpenMachineCodeAsync()
    {
        var text = await _files.PickTextFileAsync("选择机器码文件");
        if (text == null)
        {
            return;
        }

        Workspace.SerialNo = text.Trim();
        SetStatus("机器码已加载。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task OpenPrivateKeyAsync()
    {
        var text = await _files.PickTextFileAsync("选择私钥 PEM 文件");
        if (text == null)
        {
            return;
        }

        Workspace.PrivateKey = text.Trim();
        await _files.SaveAppDataTextAsync(PrivateKeyFileName, Workspace.PrivateKey);
        SetStatus("私钥已加载并保存到本机。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task OpenPublicKeyAsync()
    {
        var text = await _files.PickTextFileAsync("选择公钥 PEM 文件");
        if (text == null)
        {
            return;
        }

        Workspace.PublicKey = text.Trim();
        await _files.SaveAppDataTextAsync(PublicKeyFileName, Workspace.PublicKey);
        SetStatus("公钥已加载。", StatusKind.Success);
    }

    /// <summary>快捷设置授权期限：起始取今天（或已选未来起始），终止 = 起始 + N 个月。</summary>
    [RelayCommand]
    private void SetDuration(string? monthsText)
    {
        if (!int.TryParse(monthsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var months)
            || months <= 0)
        {
            return;
        }

        var today = DateTime.Today;
        var start = Workspace.StartDate.Date >= today ? Workspace.StartDate.Date : today;
        Workspace.IsPermanent = false;
        Workspace.StartDate = start;
        Workspace.EndDate = start.AddMonths(months);
        SetStatus($"授权时间已设为 {start:yyyy-MM-dd} 至 {Workspace.EndDate:yyyy-MM-dd}。", StatusKind.Info);
    }

    [RelayCommand]
    private void SetPermanent()
    {
        Workspace.IsPermanent = true;
        Workspace.LicenseType = LicenseTypes.Official;
        SetStatus("已设为永久正式授权。", StatusKind.Info);
    }

    [RelayCommand]
    private async Task GenerateLicenseAsync()
    {
        var machineCodes = SplitNonEmptyLines(Workspace.SerialNo);
        if (machineCodes.Count == 0)
        {
            SetStatus("请先加载目标机器码。", StatusKind.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(Workspace.PrivateKey))
        {
            SetStatus("请先加载私钥。", StatusKind.Warning);
            return;
        }

        if (!Workspace.IsPermanent && Workspace.EndDate <= Workspace.StartDate)
        {
            SetStatus("授权终止时间必须大于起始时间。", StatusKind.Warning);
            return;
        }

        try
        {
            IsBusy = true;
            var claims = ParseClaims(Workspace.ClaimsText);
            var startUtc = new DateTimeOffset(Workspace.StartDate.Date, TimeZoneInfo.Local.GetUtcOffset(Workspace.StartDate.Date)).ToUniversalTime();
            DateTimeOffset? endUtc = Workspace.IsPermanent
                ? null
                : new DateTimeOffset(Workspace.EndDate.Date.AddDays(1).AddSeconds(-1), TimeZoneInfo.Local.GetUtcOffset(Workspace.EndDate.Date)).ToUniversalTime();

            var issuedTokens = await Task.Run(() =>
            {
                var list = new List<string>(machineCodes.Count);
                foreach (var code in machineCodes)
                {
                    var request = new LicenseIssueRequest
                    {
                        MachineCode = code,
                        Product = Workspace.Product,
                        Scope = Workspace.Scope,
                        Type = Workspace.LicenseType,
                        IsPermanent = Workspace.IsPermanent,
                        StartTime = startUtc,
                        EndTime = endUtc,
                        WarnDays = Math.Max(0, Workspace.WarnDays),
                        Customer = Workspace.Customer,
                        Claims = claims,
                    };
                    list.Add(Signer.IssueLicense(request, Workspace.PrivateKey));
                }

                return list;
            });

            var output = string.Join(Environment.NewLine, issuedTokens);
            Workspace.LicenseCode = output;
            await _files.SaveAppDataTextAsync(LicenseFileName, output);
            SetStatus(
                issuedTokens.Count == 1
                    ? "v3 授权文件已生成，可点击“分享/保存”或“复制授权码”。"
                    : $"已批量生成 {issuedTokens.Count} 份 v3 授权码（每行一份），可直接复制或在服务端后台一键批量导入。",
                StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("生成授权文件失败：" + ex.Message, StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ShareLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
        {
            SetStatus("请先生成或打开授权文件。", StatusKind.Warning);
            return;
        }

        try
        {
            await _files.ShareTextFileAsync(LicenseFileName, Workspace.LicenseCode, "分享授权文件");
            SetStatus("已打开分享面板。", StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("分享失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task OpenLicenseAsync()
    {
        var text = await _files.PickTextFileAsync("选择授权文件");
        if (text == null)
        {
            return;
        }

        try
        {
            var lines = SplitNonEmptyLines(text);
            if (lines.Count == 0)
            {
                SetStatus("授权文件为空。", StatusKind.Error);
                return;
            }

            var payload = Signer.ParseLicense(lines[0]);
            if (payload == null)
            {
                SetStatus("授权文件无效（需要 v3 的 UGL3. 格式）。", StatusKind.Error);
                return;
            }

            Workspace.LicenseCode = text.Trim();
            Workspace.Product = payload.Product;
            Workspace.Scope = payload.Scope;
            Workspace.LicenseType = payload.Type;
            Workspace.IsPermanent = payload.IsPermanent;
            Workspace.StartDate = payload.StartTimeUtc.ToLocalTime().Date;
            if (payload.EndTimeUtc.HasValue)
            {
                Workspace.EndDate = payload.EndTimeUtc.Value.ToLocalTime().Date;
            }

            Workspace.WarnDays = payload.WarnDays;
            Workspace.Customer = payload.Customer ?? string.Empty;
            Workspace.ClaimsText = FormatClaims(payload.Claims);

            var check = LicenseCore.VerifySignatureAndMetadata(lines[0], Workspace.PublicKey);
            if (check.SerialNoDetail != null)
            {
                Workspace.SerialNo = check.SerialNoDetail.SerialNo;
            }

            SetStatus(
                lines.Count == 1 ? "授权文件已加载。" : $"已加载包含 {lines.Count} 份授权的文件（表单已回填首条配置）。",
                StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus("加载授权文件失败：" + ex.Message, StatusKind.Error);
        }
    }

    [RelayCommand]
    private async Task TestLicenseAsync()
    {
        var lines = SplitNonEmptyLines(Workspace.LicenseCode);
        if (lines.Count == 0)
        {
            SetStatus("请先加载或生成授权文件。", StatusKind.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(Workspace.PublicKey))
        {
            SetStatus("测试授权需要先加载公钥。", StatusKind.Warning);
            return;
        }

        var builder = new StringBuilder();
        var allValid = true;
        for (var i = 0; i < lines.Count; i++)
        {
            var result = LicenseCore.VerifySignatureAndMetadata(lines[i], Workspace.PublicKey);
            if (!result.IsValid)
            {
                allValid = false;
            }

            if (lines.Count > 1)
            {
                builder.AppendLine($"=== 第 {i + 1} 份 ===");
            }

            builder.AppendLine(result.ToDisplayString());
            builder.AppendLine();
        }

        SetStatus(
            allValid ? $"签名和元数据校验通过（共 {lines.Count} 份）。" : "部分或全部授权校验失败，请查看详情。",
            allValid ? StatusKind.Success : StatusKind.Error);

        await _files.ShowAlertAsync("授权文件检查", builder.ToString().TrimEnd());
    }

    [RelayCommand]
    private async Task CopyLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.LicenseCode))
        {
            SetStatus("没有可复制的授权码。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(Workspace.LicenseCode);
        SetStatus("授权码已复制。", StatusKind.Success);
    }

    [RelayCommand]
    private async Task CopySerialNoAsync()
    {
        if (string.IsNullOrWhiteSpace(Workspace.SerialNo))
        {
            SetStatus("没有可复制的机器码。", StatusKind.Warning);
            return;
        }

        await _files.CopyTextAsync(Workspace.SerialNo);
        SetStatus("机器码已复制。", StatusKind.Success);
    }

    private static List<string> SplitNonEmptyLines(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? new List<string>()
            : text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();

    private static Dictionary<string, string> ParseClaims(string? text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
        {
            return map;
        }

        foreach (var line in SplitNonEmptyLines(text))
        {
            var idx = line.IndexOf('=');
            if (idx <= 0)
            {
                continue;
            }

            var key = line[..idx].Trim();
            var value = line[(idx + 1)..].Trim();
            if (key.Length > 0 && value.Length > 0)
            {
                map[key] = value;
            }
        }

        return map;
    }

    private static string FormatClaims(Dictionary<string, string>? claims)
    {
        if (claims == null || claims.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(Environment.NewLine, claims.Select(kv => $"{kv.Key}={kv.Value}"));
    }
}
