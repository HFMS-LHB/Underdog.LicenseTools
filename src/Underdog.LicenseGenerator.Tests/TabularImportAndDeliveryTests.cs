using System.IO.Compression;
using System.Text;
using System.Text.Json;
using MiniExcelLibs;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class TabularImportAndDeliveryTests
{
    private static string MakeMachineCode(string id)
    {
        var machine = new LicenseMachineInfo
        {
            RequiredMatchCount = 2,
            Components = new() { ["UUID"] = id, ["CPU"] = "C-" + id, ["BIOS"] = "B-" + id }
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(machine);
        var b64Url = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return "UGM3." + b64Url;
    }

    [Fact]
    public void ExcelImport_SuggestsSavedMapping_FlagsBlankDuplicateInvalid_AndIgnoresReservedClaims()
    {
        var code1 = MakeMachineCode("CAB01");
        var code2 = MakeMachineCode("CAB02");

        // 构造模拟业务系统导出的多列 Excel（含有效、未激活空码、重复行、错误码、OEM渠道保留字 default）
        var rows = new List<Dictionary<string, object>>
        {
            new() { ["设备编号"] = "CAB-001", ["柜型编码"] = "S200", ["OEM渠道"] = "dealer-alpha", ["UGM3机器码"] = code1 },
            new() { ["设备编号"] = "CAB-002", ["柜型编码"] = "M100", ["OEM渠道"] = "default", ["UGM3机器码"] = code2 },
            new() { ["设备编号"] = "CAB-003", ["柜型编码"] = "S200", ["OEM渠道"] = "dealer-alpha", ["UGM3机器码"] = "" },
            new() { ["设备编号"] = "CAB-001-DUP", ["柜型编码"] = "S200", ["OEM渠道"] = "dealer-alpha", ["UGM3机器码"] = code1 },
            new() { ["设备编号"] = "CAB-BAD", ["柜型编码"] = "S200", ["OEM渠道"] = "", ["UGM3机器码"] = "INVALID-CODE" },
        };

        using var ms = new MemoryStream();
        MiniExcel.SaveAs(ms, rows, sheetName: "设备机器码", excelType: ExcelType.XLSX);
        var xlsxBytes = ms.ToArray();

        var table = TabularBatchImportService.ReadTable(xlsxBytes, "devices.xlsx");
        Assert.True(table.IsExcel);
        Assert.Equal("设备机器码", table.ActiveSheetName);
        Assert.Equal(5, table.Rows.Count);

        var scopePreset = new ScopePreset
        {
            Claims =
            [
                new ClaimFieldSchema
                {
                    Key = "oemCode",
                    Label = "OEM渠道",
                    ValueType = ClaimValueType.Slug,
                    ReservedValues = ["universal", "default"]
                },
                new ClaimFieldSchema
                {
                    Key = "deviceModel",
                    Label = "柜型编码",
                    ValueType = ClaimValueType.String
                }
            ]
        };

        var profile = new ProductProfile
        {
            Name = "DemoProduct",
            ProductCode = "DemoProd",
            ScopePresets = new(StringComparer.OrdinalIgnoreCase) { [LicenseScopes.Device] = scopePreset },
            ImportMappings =
            [
                new ImportMappingPreset
                {
                    Name = "管理端导出表",
                    Scope = LicenseScopes.Device,
                    MachineCodeColumn = "UGM3机器码",
                    TargetLabelColumn = "设备编号",
                    ClaimColumns = new(StringComparer.OrdinalIgnoreCase)
                    {
                        ["deviceModel"] = "柜型编码",
                        ["oemCode"] = "OEM渠道"
                    },
                    IgnoreReservedClaimValues = true
                }
            ]
        };

        // 命中方案保存的列映射预设
        var suggestion = TabularBatchImportService.SuggestMapping(table.Headers, profile, LicenseScopes.Device);
        Assert.True(suggestion.MatchedSavedPreset);
        Assert.Equal("管理端导出表", suggestion.MatchedPresetName);
        Assert.Equal("UGM3机器码", suggestion.Mapping.MachineCodeColumn);
        Assert.Equal("设备编号", suggestion.Mapping.TargetLabelColumn);

        var preview = TabularBatchImportService.BuildPreviewRows(table, suggestion.Mapping, scopePreset);
        Assert.Equal(5, preview.Count);

        // 第 1 行（Excel 行 2）：就绪且保留 oemCode=dealer-alpha & deviceModel=S200
        Assert.Equal(TabularImportRowStatus.Ready, preview[0].Status);
        Assert.Equal("CAB-001", preview[0].TargetLabel);
        Assert.Equal("dealer-alpha", preview[0].ClaimOverrides["oemCode"]);
        Assert.Equal("S200", preview[0].ClaimOverrides["deviceModel"]);

        // 第 2 行（Excel 行 3）：就绪，但 OEM渠道="default" 为保留字被自动忽略（回退客户/方案默认）
        Assert.Equal(TabularImportRowStatus.Ready, preview[1].Status);
        Assert.False(preview[1].ClaimOverrides.ContainsKey("oemCode"));
        Assert.Equal("M100", preview[1].ClaimOverrides["deviceModel"]);

        // 第 3 行：空机器码跳过
        Assert.Equal(TabularImportRowStatus.SkippedEmptyMachineCode, preview[2].Status);
        Assert.False(preview[2].IsSelectedByDefault);

        // 第 4 行：重复机器码跳过
        Assert.Equal(TabularImportRowStatus.DuplicateMachineCode, preview[3].Status);
        Assert.False(preview[3].IsSelectedByDefault);

        // 第 5 行：非法机器码
        Assert.Equal(TabularImportRowStatus.InvalidMachineCode, preview[4].Status);
        Assert.False(preview[4].IsSelectedByDefault);
    }

    [Fact]
    public void CsvImport_HeuristicAutoMapping_WorksWithoutSavedPreset()
    {
        var code1 = MakeMachineCode("CSV01");
        var csv = $"设备编号,UGM3机器码\nDEV-01,{code1}\n";
        var bytes = Encoding.UTF8.GetBytes(csv);

        var table = TabularBatchImportService.ReadTable(bytes, "batch.csv");
        Assert.False(table.IsExcel);
        Assert.Single(table.Rows);

        var suggestion = TabularBatchImportService.SuggestMapping(table.Headers, activeProfile: null, LicenseScopes.Device);
        Assert.False(suggestion.MatchedSavedPreset);
        Assert.Equal("UGM3机器码", suggestion.Mapping.MachineCodeColumn);
        Assert.Equal("设备编号", suggestion.Mapping.TargetLabelColumn);

        var preview = TabularBatchImportService.BuildPreviewRows(table, suggestion.Mapping);
        Assert.Single(preview);
        Assert.Equal(TabularImportRowStatus.Ready, preview[0].Status);
        Assert.Equal("DEV-01", preview[0].TargetLabel);
    }

    [Fact]
    public void DeliveryPackager_GeneratesCleanFileNames_ZipWithManifest_AndExcelManifest()
    {
        var day = new DateTime(2026, 12, 24);
        var singleName = LicenseDeliveryPackager.BuildDefaultFileName("星辰/科技", "ykPassportSys", "device", 1, "CAB:001", ".lic", day);
        Assert.Equal("星辰_科技_ykPassportSys_device_CAB_001_20261224.lic", singleName);

        var batchZipName = LicenseDeliveryPackager.BuildDefaultFileName("星辰科技", "ykPassportSys", "device", 12, null, ".zip", day);
        Assert.Equal("星辰科技_ykPassportSys_device_batch12_20261224.zip", batchZipName);

        var now = DateTimeOffset.UtcNow;
        var items = new[]
        {
            new IssuedLicenseArtifact(1, "CAB-001", "lic1", "Demo", "星辰科技", "device", "official", false, now, now.AddYears(1), "UGM3.1", "AABBCC112233", new() { ["oemCode"] = "dealer-a" }, "UGL3.TOKEN1"),
            new IssuedLicenseArtifact(2, "CAB-002", "lic2", "Demo", "星辰科技", "device", "official", true, now, null, "UGM3.2", "DDEEFF445566", new() { ["oemCode"] = "dealer-a" }, "UGL3.TOKEN2")
        };

        // 校验 ZIP 结构与 manifest.csv 内容
        var zipBytes = LicenseDeliveryPackager.BuildPerDeviceZipBytes(items);
        using (var zipMs = new MemoryStream(zipBytes))
        using (var archive = new ZipArchive(zipMs, ZipArchiveMode.Read))
        {
            Assert.Equal(3, archive.Entries.Count);
            Assert.Contains(archive.Entries, e => e.FullName == "CAB-001_aabbcc.lic");
            Assert.Contains(archive.Entries, e => e.FullName == "CAB-002_ddeeff.lic");
            var manifest = archive.GetEntry("manifest.csv");
            Assert.NotNull(manifest);
            using var reader = new StreamReader(manifest!.Open(), Encoding.UTF8);
            var manifestText = reader.ReadToEnd();
            Assert.Contains("CAB-001", manifestText);
            Assert.Contains("UGL3.TOKEN1", manifestText);
            Assert.Contains("oemCode=dealer-a", manifestText);
        }

        // 校验 Excel 对照表可回读
        var excelBytes = LicenseDeliveryPackager.BuildManifestExcelBytes(items);
        var reread = TabularBatchImportService.ReadTable(excelBytes, "result.xlsx");
        Assert.Equal(2, reread.Rows.Count);
        Assert.Equal("CAB-001", reread.Rows[0].Cells["设备标签"]);
        Assert.Equal("UGL3.TOKEN1", reread.Rows[0].Cells["UGL3授权码"]);
        Assert.Equal("永久", reread.Rows[1].Cells["终止日期"]);
    }
}
