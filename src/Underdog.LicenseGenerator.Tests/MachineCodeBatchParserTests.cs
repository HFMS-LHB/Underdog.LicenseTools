using System.Text.Json;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Services;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class MachineCodeBatchParserTests
{
    private static string MakeMachineCode(Dictionary<string, string> components, int required = 2)
    {
        var machine = new LicenseMachineInfo
        {
            RequiredMatchCount = required,
            Components = components
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(machine);
        var b64Url = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return "UGM3." + b64Url;
    }

    [Fact]
    public void Parse_PreservesExactEditorLineNumbersAcrossBlankLines_AndDetectsDuplicates()
    {
        var code1 = MakeMachineCode(new() { ["UUID"] = "AAA", ["CPU"] = "C1", ["BIOS"] = "B1" });
        var code2 = MakeMachineCode(new() { ["UUID"] = "BBB", ["CPU"] = "C2", ["BIOS"] = "B2" });

        // 第 2 行为空行，第 3 行为错误行，第 5 行为带标签重复行
        var raw = string.Join("\n",
            $"CAB-001,{code1}",
            "",
            "BAD-LINE",
            $"CAB-002\t{code2}",
            code1);

        var result = MachineCodeBatchParser.Parse(raw);

        Assert.Equal(4, result.TotalNonEmptyCount);
        Assert.Equal(2, result.ValidUniqueLines.Count);
        Assert.Equal(1, result.InvalidCount);
        Assert.Equal(1, result.DuplicateCount);

        // 真实行号必须为 3（而非跳过空行后的 2）
        Assert.Equal(3, result.InvalidLines[0].LineNumber);
        Assert.Contains("第 3 行", result.InvalidLines[0].Error);

        // 标签解析正确
        Assert.Equal("CAB-001", result.ValidUniqueLines[0].TargetLabel);
        Assert.Equal(code1, result.ValidUniqueLines[0].MachineCode);
        Assert.Equal("CAB-002", result.ValidUniqueLines[1].TargetLabel);

        // 重复行定位正确
        Assert.Equal(5, result.DuplicateLines[0].LineNumber);
        Assert.Equal(1, result.DuplicateLines[0].DuplicateOfLineNumber);

        // 去重后移除第 5 行重复，保留第 1/3/4 行
        var deduped = MachineCodeBatchParser.DeduplicateText(raw);
        var reparsed = MachineCodeBatchParser.Parse(deduped);
        Assert.Equal(0, reparsed.DuplicateCount);
        Assert.Equal(2, reparsed.ValidUniqueLines.Count);
        Assert.Equal(1, reparsed.InvalidCount);
    }

    [Fact]
    public void ComputeMachineHash_IsOrderIndependent()
    {
        var m1 = new LicenseMachineInfo
        {
            RequiredMatchCount = 2,
            Components = new() { ["CPU"] = "X", ["UUID"] = "Y", ["BIOS"] = "Z" }
        };
        var m2 = new LicenseMachineInfo
        {
            RequiredMatchCount = 2,
            Components = new() { ["bios"] = "Z", ["uuid"] = "Y", ["cpu"] = "X" }
        };

        var h1 = MachineCodeBatchParser.ComputeMachineHash(m1);
        var h2 = MachineCodeBatchParser.ComputeMachineHash(m2);
        Assert.NotEmpty(h1);
        Assert.Equal(h1, h2);
    }
}
