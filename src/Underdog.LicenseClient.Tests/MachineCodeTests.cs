using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

using Underdog.LicenseClient;
using Underdog.LicenseSigning;

using Xunit;

using Client = Underdog.LicenseClient.LicenseClient;
using Signer = Underdog.LicenseSigning.LicenseSigner;

namespace Underdog.LicenseClient.Tests
{
    public class MachineCodeTests
    {
        private const string FixedUuid = "4C4C4544-0032-3510-8051-B3C04F4E4432";
        private const string FixedSystemSerial = "SYS123456";
        private const string FixedBaseBoard = "BB123456";
        private const string FixedBios = "BIOS123456";
        private const string FixedCpu = "BFEBFBFF000906EA";

        [Fact]
        public void Catalog_RoundTripsCodes()
        {
            foreach (var descriptor in HardwareComponentCatalog.All)
            {
                Assert.True(HardwareComponentCatalog.TryGetByCode(descriptor.Code, out var found));
                Assert.NotNull(found);
                Assert.Equal(descriptor.Component, found!.Component);
            }

            var codes = HardwareComponentCatalog
                .Enumerate(HardwareComponent.Default)
                .Select(d => d.Code)
                .ToArray();
            Assert.Equal(new[] { "UUID", "SYS", "BB", "BIOS", "CPU" }, codes);
        }

        [Fact]
        public void Normalizer_RejectsPlaceholdersAndNormalizesValues()
        {
            Assert.Null(HardwareValueNormalizer.Normalize(null));
            Assert.Null(HardwareValueNormalizer.Normalize("   "));
            Assert.Null(HardwareValueNormalizer.Normalize("Default string"));
            Assert.Null(HardwareValueNormalizer.Normalize("To be filled by O.E.M."));
            Assert.Equal("ABC 123", HardwareValueNormalizer.Normalize(" abc   123 "));

            Assert.Equal(FixedUuid, HardwareValueNormalizer.NormalizeUuid("{" + FixedUuid.ToLowerInvariant() + "}"));
            Assert.Null(HardwareValueNormalizer.NormalizeUuid("not-a-uuid"));
            Assert.Null(HardwareValueNormalizer.NormalizeUuid("00000000-0000-0000-0000-000000000000"));

            Assert.Equal("AABBCCDDEEFF", HardwareValueNormalizer.NormalizeMac("aa-bb-cc-dd-ee-ff"));
            Assert.Equal("AABBCCDDEEFF", HardwareValueNormalizer.NormalizeMac("AA:BB:CC:DD:EE:FF"));
            Assert.Null(HardwareValueNormalizer.NormalizeMac("00:00:00:00:00:00"));
            Assert.Null(HardwareValueNormalizer.NormalizeMac("not-a-mac"));

            Assert.Equal("1A2B3C4D", HardwareValueNormalizer.NormalizeVolumeSerial("1a2b3c4d"));
            Assert.Null(HardwareValueNormalizer.NormalizeVolumeSerial("00000000"));
        }

        [Fact]
        public void GenSerialNo_IsDeterministicAndUsesUgm3Format()
        {
            var provider = CreateDefaultProvider();
            var first = GenerateSerialNo(HardwareOptions.Default, provider);
            var second = GenerateSerialNo(HardwareOptions.Default, provider);

            Assert.StartsWith("UGM3.", first, StringComparison.Ordinal);
            Assert.Equal(first, second);

            var detail = Client.GetSerialNoDetail(first);
            Assert.NotNull(detail);
            Assert.Equal(5, detail!.Components.Count);
            // 默认自动 N-1：5 项硬件 -> 要求至少 4 项一致
            Assert.Equal(4, detail.RequiredMatchCount);
            Assert.Equal(FixedUuid, detail.Components.Single(c => c.Code == "UUID").Value);
        }

        [Fact]
        public void GenSerialNo_AutoTolerantRequiresAllWhenTwoOrFewerComponents()
        {
            var twoProvider = new FakeHardwareProvider(new Dictionary<HardwareComponent, string?>
            {
                [HardwareComponent.MachineGuid] = "MG001",
                [HardwareComponent.Cpu] = FixedCpu,
            });
            var twoCode = GenerateSerialNo(HardwareOptions.LinuxDefault, twoProvider);
            var twoDetail = Client.GetSerialNoDetail(twoCode);
            Assert.NotNull(twoDetail);
            Assert.Equal(2, twoDetail!.Components.Count);
            Assert.Equal(0, twoDetail.RequiredMatchCount); // 全部一致

            var threeProvider = twoProvider.With(HardwareComponent.Disk, "DISK001");
            var threeCode = GenerateSerialNo(HardwareOptions.LinuxDefault, threeProvider);
            var threeDetail = Client.GetSerialNoDetail(threeCode);
            Assert.NotNull(threeDetail);
            Assert.Equal(3, threeDetail!.Components.Count);
            Assert.Equal(2, threeDetail.RequiredMatchCount); // 3 中 2
        }

        [Fact]
        public void GenSerialNo_ThrowsWhenNoHardwareIsAvailable()
        {
            var provider = new FakeHardwareProvider(new Dictionary<HardwareComponent, string?>());
            Assert.Throws<InvalidOperationException>(
                () => Client.GenSerialNoCore(HardwareOptions.Default, new HardwareCollector(provider)));
        }

        [Fact]
        public void GetSerialNoDetail_RejectsInvalidFormats()
        {
            Assert.Null(Client.GetSerialNoDetail("not-ugm3"));
            Assert.Null(Client.GetSerialNoDetail("UGM3.not-base64!!!"));
            var badCode = "UGM3." + SerialNoFormat.Base64UrlEncode(
                Encoding.UTF8.GetBytes("{\"requiredMatchCount\":0,\"components\":{\"XX\":\"123\"}}"));
            Assert.Null(Client.GetSerialNoDetail(badCode));
        }

        [Fact]
        public void License_RoundTrip_FullPayloadSignedAndTamperProof()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.StrictDefault, provider);
            var now = DateTimeOffset.UtcNow;

            var license = Signer.IssueLicense(new LicenseIssueRequest
            {
                MachineCode = serialNo,
                Product = "ykPassportSys",
                Scope = LicenseScopes.Device,
                Type = LicenseTypes.Trial,
                StartTime = now.AddHours(-1),
                EndTime = now.AddDays(60),
                WarnDays = 15,
                Customer = "测试单位",
                Claims = new Dictionary<string, string>
                {
                    ["deviceModel"] = "NEW-2026",
                },
            }, keys.PrivateKey);

            Assert.StartsWith("UGL3.", license, StringComparison.Ordinal);

            var result = Client.VerifyLicenseDetailCore(license, keys.PublicKey, provider, new LicenseValidationOptions
            {
                ExpectedProduct = "ykPassportSys",
                ExpectedScope = LicenseScopes.Device,
                ReferenceUtcNow = now,
            });

            Assert.True(result.IsValid, result.ToDisplayString());
            Assert.Equal(LicenseStatus.Valid, result.Status);
            Assert.Equal("NEW-2026", result.Payload!.GetClaim("deviceModel"));
            Assert.Equal(60, result.RemainingDays);

            // 篡改载荷中的 endTime 后必须验签失败（彻底修复 v2 漏洞）
            var parts = license.Split('.');
            var payloadJson = Encoding.UTF8.GetString(SerialNoFormat.Base64UrlDecode(parts[1])!);
            var tamperedPayload = JsonSerializer.Deserialize<LicensePayload>(payloadJson, SerialNoFormat.JsonOptions)!;
            tamperedPayload.EndTime = now.AddYears(10).ToUnixTimeSeconds();
            var tamperedB64 = SerialNoFormat.Base64UrlEncode(
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(tamperedPayload, SerialNoFormat.JsonOptions)));
            var tamperedLicense = $"UGL3.{tamperedB64}.{parts[2]}";

            var tamperedResult = Client.VerifyLicenseDetailCore(tamperedLicense, keys.PublicKey, provider);
            Assert.False(tamperedResult.IsValid);
            Assert.Equal(LicenseStatus.InvalidSignature, tamperedResult.Status);
        }

        [Fact]
        public void License_PermanentAndExpiringSoonAndProductScopeIsolation()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var now = DateTimeOffset.UtcNow;

            var permanentLic = Signer.IssueLicense(new LicenseIssueRequest
            {
                MachineCode = serialNo,
                Product = "standaloneApp",
                IsPermanent = true,
                StartTime = now.AddDays(-1),
            }, keys.PrivateKey);

            var permResult = Client.VerifyLicenseDetailCore(permanentLic, keys.PublicKey, provider, new LicenseValidationOptions
            {
                ExpectedProduct = "standaloneApp",
                ExpectedScope = LicenseScopes.Standalone,
                ReferenceUtcNow = now.AddYears(50),
            });
            Assert.True(permResult.IsValid);
            Assert.Equal(LicenseStatus.Valid, permResult.Status);
            Assert.Null(permResult.RemainingDays);

            // Scope 隔离：设备授权不能冒充服务端授权
            var deviceLic = Signer.IssueLicense(new LicenseIssueRequest
            {
                MachineCode = serialNo,
                Product = "ykPassportSys",
                Scope = LicenseScopes.Device,
                Type = LicenseTypes.Trial,
                StartTime = now.AddDays(-1),
                EndTime = now.AddDays(10),
                WarnDays = 15,
            }, keys.PrivateKey);

            var wrongScope = Client.VerifyLicenseDetailCore(deviceLic, keys.PublicKey, provider, new LicenseValidationOptions
            {
                ExpectedProduct = "ykPassportSys",
                ExpectedScope = LicenseScopes.Server,
                ReferenceUtcNow = now,
            });
            Assert.False(wrongScope.IsValid);
            Assert.Equal(LicenseStatus.ScopeMismatch, wrongScope.Status);

            // 预警期内仍有效但状态为 ExpiringSoon
            var warnResult = Client.VerifyLicenseDetailCore(deviceLic, keys.PublicKey, provider, new LicenseValidationOptions
            {
                ExpectedProduct = "ykPassportSys",
                ExpectedScope = LicenseScopes.Device,
                ReferenceUtcNow = now,
            });
            Assert.True(warnResult.IsValid);
            Assert.True(warnResult.IsExpiringSoon);
            Assert.Equal(LicenseStatus.ExpiringSoon, warnResult.Status);
            Assert.Equal(10, warnResult.RemainingDays);
        }

        [Fact]
        public void License_TolerantMatchAndCrossPlatformHardwareMatch()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            // 默认 5 项自动要求 4 项一致
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var now = DateTimeOffset.UtcNow;

            var license = Signer.IssueLicense(new LicenseIssueRequest
            {
                MachineCode = serialNo,
                Product = "ykPassportSys",
                Scope = LicenseScopes.Device,
                StartTime = now.AddHours(-1),
                EndTime = now.AddDays(30),
            }, keys.PrivateKey);

            // 更换 1 个部件（主板）仍允许通过
            var oneChanged = provider.With(HardwareComponent.BaseBoard, "BB999999");
            var oneChangedResult = Client.VerifyLicenseDetailCore(license, keys.PublicKey, oneChanged);
            Assert.True(oneChangedResult.IsValid, oneChangedResult.ToDisplayString());
            Assert.Equal(4, oneChangedResult.MatchedCount);

            // 服务端跨端比对远端上位机上报的 UGM3 机器码
            var check = LicenseCore.VerifySignatureAndMetadata(license, keys.PublicKey);
            Assert.True(check.IsValid);
            var oneChangedCode = GenerateSerialNo(HardwareOptions.Default, oneChanged);
            var (matched1, _) = LicenseCore.MatchHardware(check.Payload!.Machine, oneChangedCode);
            Assert.True(matched1);

            // 更换 2 个部件应失败
            var twoChanged = oneChanged.With(HardwareComponent.Bios, "BIOS999999");
            var twoChangedCode = GenerateSerialNo(HardwareOptions.Default, twoChanged);
            var (matched2, _) = LicenseCore.MatchHardware(check.Payload!.Machine, twoChangedCode);
            Assert.False(matched2);
        }

        [Fact]
        public void VerifyAndTrack_SupportsToleranceDetectsRollbackAndRecovers()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var baseTime = new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero);

            var license = Signer.IssueLicense(new LicenseIssueRequest
            {
                MachineCode = serialNo,
                Product = "standaloneDemo",
                StartTime = baseTime.AddDays(-1),
                EndTime = baseTime.AddDays(30),
            }, keys.PrivateKey);

            var directory = Path.Combine(Path.GetTempPath(), "underdog-v3-track-" + Guid.NewGuid().ToString("N"));
            var statePath = Path.Combine(directory, "license.state");
            try
            {
                // 首次校验写入高水位
                var r1 = Client.VerifyAndTrackCore(license, keys.PublicKey, statePath, provider, new LicenseValidationOptions
                {
                    ExpectedProduct = "standaloneDemo",
                    ReferenceUtcNow = baseTime,
                });
                Assert.True(r1.IsValid, r1.ToDisplayString());

                // 同一秒重复调用应通过（修复 v2 缺陷）
                var r2 = Client.VerifyAndTrackCore(license, keys.PublicKey, statePath, provider, new LicenseValidationOptions
                {
                    ExpectedProduct = "standaloneDemo",
                    ReferenceUtcNow = baseTime,
                });
                Assert.True(r2.IsValid, r2.ToDisplayString());

                // 回拨 5 分钟（在默认 10 分钟容忍内）应通过
                var r3 = Client.VerifyAndTrackCore(license, keys.PublicKey, statePath, provider, new LicenseValidationOptions
                {
                    ExpectedProduct = "standaloneDemo",
                    ReferenceUtcNow = baseTime.AddMinutes(-5),
                });
                Assert.True(r3.IsValid, r3.ToDisplayString());

                // 回拨 15 分钟应触发 ClockRollback
                var r4 = Client.VerifyAndTrackCore(license, keys.PublicKey, statePath, provider, new LicenseValidationOptions
                {
                    ExpectedProduct = "standaloneDemo",
                    ReferenceUtcNow = baseTime.AddMinutes(-15),
                });
                Assert.False(r4.IsValid);
                Assert.True(r4.ClockRollbackDetected);
                Assert.Equal(LicenseStatus.ClockRollback, r4.Status);

                // 调回正确时间后自动恢复
                var r5 = Client.VerifyAndTrackCore(license, keys.PublicKey, statePath, provider, new LicenseValidationOptions
                {
                    ExpectedProduct = "standaloneDemo",
                    ReferenceUtcNow = baseTime.AddMinutes(1),
                });
                Assert.True(r5.IsValid, r5.ToDisplayString());

                // 篡改状态文件应报 StateCorrupted
                File.WriteAllText(statePath, "corrupted-content");
                var r6 = Client.VerifyAndTrackCore(license, keys.PublicKey, statePath, provider, new LicenseValidationOptions
                {
                    ExpectedProduct = "standaloneDemo",
                    ReferenceUtcNow = baseTime.AddMinutes(2),
                });
                Assert.False(r6.IsValid);
                Assert.Equal(LicenseStatus.StateCorrupted, r6.Status);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        [Fact]
        public void RealHardware_SerialNoAndRoundTrip()
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                return;
            }

            var first = Client.GenSerialNo();
            var second = Client.GenSerialNo();
            Assert.StartsWith("UGM3.", first, StringComparison.Ordinal);
            Assert.Equal(first, second);

            var keys = CreateKeys();
            var now = DateTimeOffset.UtcNow;
            var license = Signer.IssueLicense(new LicenseIssueRequest
            {
                MachineCode = first,
                StartTime = now.AddHours(-1),
                EndTime = now.AddDays(30),
            }, keys.PrivateKey);

            var result = Client.VerifyLicenseDetail(license, keys.PublicKey);
            Assert.True(result.IsValid, result.ToDisplayString());
            Assert.NotEmpty(result.HardwareMatches);
        }

        private static FakeHardwareProvider CreateDefaultProvider()
            => new(new Dictionary<HardwareComponent, string?>
            {
                [HardwareComponent.SystemUuid] = FixedUuid,
                [HardwareComponent.SystemSerial] = FixedSystemSerial,
                [HardwareComponent.BaseBoard] = FixedBaseBoard,
                [HardwareComponent.Bios] = FixedBios,
                [HardwareComponent.Cpu] = FixedCpu,
            });

        private static string GenerateSerialNo(HardwareOptions options, FakeHardwareProvider provider)
            => Client.GenSerialNoCore(options, new HardwareCollector(provider));

        private static (string PublicKey, string PrivateKey) CreateKeys()
        {
            var key = Signer.GenerateKeyPair();
            Assert.False(string.IsNullOrEmpty(key.publicPem));
            Assert.False(string.IsNullOrEmpty(key.privatePem));
            return (key.publicPem, key.privatePem);
        }

        private sealed class FakeHardwareProvider : IHardwareValueProvider
        {
            private readonly Dictionary<HardwareComponent, string?> _values;

            public FakeHardwareProvider(Dictionary<HardwareComponent, string?> values)
            {
                _values = values;
            }

            public HardwareComponentValue Read(HardwareComponent component)
            {
                return _values.TryGetValue(component, out var value) && !string.IsNullOrEmpty(value)
                    ? HardwareComponentValue.Available(component, value)
                    : HardwareComponentValue.Unavailable(component, "fake unavailable");
            }

            public FakeHardwareProvider With(HardwareComponent component, string? value)
            {
                var copy = new Dictionary<HardwareComponent, string?>(_values)
                {
                    [component] = value,
                };
                return new FakeHardwareProvider(copy);
            }
        }
    }
}
