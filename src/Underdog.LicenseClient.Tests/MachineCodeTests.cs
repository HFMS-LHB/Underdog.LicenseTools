using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

using Underdog.LicenseClient;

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
        public void GenSerialNo_IsDeterministicForSameHardware()
        {
            var provider = CreateDefaultProvider();
            var first = GenerateSerialNo(HardwareOptions.Default, provider);
            var second = GenerateSerialNo(HardwareOptions.Default, provider);

            Assert.False(string.IsNullOrEmpty(first));
            Assert.Equal(first, second);
        }

        [Fact]
        public void GenSerialNo_RecordsActualHardwareComponents()
        {
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var detail = Client.GetSerialNoDetail(serialNo);

            Assert.NotNull(detail);
            Assert.Equal(5, detail!.Components.Count);
            Assert.Equal(
                new[] { "UUID", "SYS", "BB", "BIOS", "CPU" },
                detail.Components.Select(c => c.Code));
            Assert.Contains("UUID", detail.ComponentSummary);
            Assert.Equal(FixedUuid, detail.Components.Single(c => c.Code == "UUID").Value);
        }

        [Fact]
        public void GenSerialNo_OmitsUnavailableComponents()
        {
            var provider = new FakeHardwareProvider(new Dictionary<HardwareComponent, string?>
            {
                [HardwareComponent.SystemUuid] = FixedUuid,
            });

            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var detail = Client.GetSerialNoDetail(serialNo);

            Assert.NotNull(detail);
            Assert.Single(detail!.Components);
            Assert.Equal("UUID", detail.Components[0].Code);
        }

        [Fact]
        public void GenSerialNo_ChangesWhenHardwareChanges()
        {
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var changed = provider.With(HardwareComponent.Cpu, "FFFFFFFF00000000");
            var changedSerialNo = GenerateSerialNo(HardwareOptions.Default, changed);

            Assert.NotEqual(serialNo, changedSerialNo);
            var detail = Client.GetSerialNoDetail(changedSerialNo);
            Assert.Equal("FFFFFFFF00000000", detail!.Components.Single(c => c.Code == "CPU").Value);
        }

        [Fact]
        public void GenSerialNo_ThrowsWhenNoHardwareIsAvailable()
        {
            var provider = new FakeHardwareProvider(new Dictionary<HardwareComponent, string?>());
            Assert.Throws<InvalidOperationException>(
                () => Client.GenSerialNoCore(HardwareOptions.Default, new HardwareCollector(provider)));
        }

        [Fact]
        public void Payload_RejectsUnknownOrDuplicateCodes()
        {
            Assert.False(SerialNoFormat.TryParsePayload("UGL2|0|XX|QQ==", out _));
            Assert.False(SerialNoFormat.TryParsePayload("UGL2|0|UUID,UUID|QQ==,QQ==", out _));
            Assert.False(SerialNoFormat.TryParsePayload("UGL2|0|UUID,BB|QQ==", out _));
            Assert.False(SerialNoFormat.TryParsePayload("not-a-ugl2-payload", out _));
        }

        [Fact]
        public void GetSerialNoDetail_RejectsNonCurrentPayload()
        {
            const string key = "0123456789ABCDEF0123456789ABCDEF";
            const string iv = "0123456789ABCDEF";
            var serialNo = SerialNoFormat.BuildSerialNo("legacy-info", key, iv);

            Assert.Null(Client.GetSerialNoDetail(serialNo));
        }

        [Fact]
        public void License_RoundTrip_VerifiesWithMatchingHardware()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var license = CreateLicense(serialNo, keys.PrivateKey);

            var result = Verify(license, keys.PublicKey, provider);

            Assert.True(result.IsValid, result.ToDisplayString());
            Assert.True(result.SignatureValid);
            Assert.True(result.HardwareValid);
            Assert.True(result.TimeValid);
            Assert.Equal(5, result.HardwareMatches.Count);
            Assert.All(result.HardwareMatches, match => Assert.True(match.Matched));
        }

        [Fact]
        public void LicenseCore_ChecksSignatureAndTimeWithoutHardware()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var license = CreateLicense(serialNo, keys.PrivateKey);

            var detail = LicenseCore.GetSerialNoDetail(serialNo);
            Assert.NotNull(detail);
            Assert.Equal(5, detail!.Components.Count);

            var result = LicenseCore.VerifySignatureAndTime(license, keys.PublicKey);

            Assert.True(result.IsValid, result.ToDisplayString());
            Assert.True(result.SignatureValid);
            Assert.True(result.TimeValid);
            Assert.NotNull(result.SerialNoDetail);

            var wrongKey = LicenseCore.VerifySignatureAndTime(license, CreateKeys().PublicKey);
            Assert.False(wrongKey.SignatureValid);
            Assert.False(wrongKey.IsValid);
        }

        [Fact]
        public void LicenseCore_ExpiredLicenseFailsTimeCheck()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var license = CreateLicense(serialNo, keys.PrivateKey, now - 7200, now - 3600);

            var result = LicenseCore.VerifySignatureAndTime(license, keys.PublicKey);

            Assert.True(result.SignatureValid);
            Assert.False(result.TimeValid);
            Assert.Contains("授权已过期", result.Error ?? string.Empty);
        }

        [Fact]
        public void License_FailsWhenOneComponentChanges()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var license = CreateLicense(serialNo, keys.PrivateKey);
            var changed = provider.With(HardwareComponent.BaseBoard, "BB999999");

            var result = Verify(license, keys.PublicKey, changed);

            Assert.False(result.IsValid);
            Assert.True(result.SignatureValid);
            Assert.False(result.HardwareValid);
            Assert.Equal(4, result.MatchedCount);
            Assert.Contains("硬件信息不匹配", result.Error ?? string.Empty);
            var failed = Assert.Single(result.HardwareMatches, m => !m.Matched);
            Assert.Equal("BB", failed.Code);
            Assert.Equal("BB123456", failed.ExpectedValue);
            Assert.Equal("BB999999", failed.ActualValue);
        }

        [Fact]
        public void License_TolerantMatchAllowsConfiguredMismatches()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var options = new HardwareOptions
            {
                Components = HardwareComponent.Default,
                RequiredMatchCount = 3,
            };
            var serialNo = GenerateSerialNo(options, provider);
            var license = CreateLicense(serialNo, keys.PrivateKey);
            var changed = provider
                .With(HardwareComponent.BaseBoard, "BB999999")
                .With(HardwareComponent.Bios, "BIOS999999");

            var result = Verify(license, keys.PublicKey, changed);

            Assert.True(result.IsValid, result.ToDisplayString());
            Assert.True(result.HardwareValid);
            Assert.Equal(3, result.MatchedCount);
            Assert.Equal(3, result.RequiredMatchCount);
        }

        [Fact]
        public void License_Expired()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var license = CreateLicense(serialNo, keys.PrivateKey, now - 7200, now - 3600);

            var result = Verify(license, keys.PublicKey, provider);

            Assert.False(result.IsValid);
            Assert.True(result.HardwareValid);
            Assert.False(result.TimeValid);
            Assert.Contains("授权已过期", result.Error ?? string.Empty);
        }

        [Fact]
        public void License_NotStarted()
        {
            var keys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var license = CreateLicense(serialNo, keys.PrivateKey, now + 3600, now + 7200);

            var result = Verify(license, keys.PublicKey, provider);

            Assert.False(result.IsValid);
            Assert.False(result.TimeValid);
            Assert.Contains("授权尚未开始", result.Error ?? string.Empty);
        }

        [Fact]
        public void License_RejectsWrongPublicKey()
        {
            var keys = CreateKeys();
            var otherKeys = CreateKeys();
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var license = CreateLicense(serialNo, keys.PrivateKey);

            var result = Verify(license, otherKeys.PublicKey, provider);

            Assert.False(result.IsValid);
            Assert.False(result.SignatureValid);
            Assert.Contains("签名验证失败", result.Error ?? string.Empty);
        }

        [Fact]
        public void RealHardware_SerialNoIsStableAcrossCalls()
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                return;
            }

            var first = Client.GenSerialNo();
            var second = Client.GenSerialNo();

            Assert.False(string.IsNullOrEmpty(first));
            Assert.Equal(first, second);

            var detail = Client.GetSerialNoDetail(first);
            Assert.NotNull(detail);
            Assert.NotEmpty(detail!.Components);

            var all = Client.GetMachineInfo(new HardwareOptions { Components = HardwareComponent.All });
            Assert.Equal(HardwareComponentCatalog.All.Count, all.Count);
        }

        [Fact]
        public void RealHardware_LicenseRoundTrip()
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                return;
            }

            var keys = CreateKeys();
            var serialNo = Client.GenSerialNo();
            Assert.False(string.IsNullOrEmpty(serialNo));

            var license = CreateLicense(serialNo, keys.PrivateKey);
            var result = Client.VerifyLicenseDetail(license, keys.PublicKey);

            Assert.True(result.IsValid, result.ToDisplayString());
            Assert.NotEmpty(result.HardwareMatches);
        }

        [Fact]
        public void VerifyAndUpdate_UpdatesLicenseAndState()
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                return;
            }

            var keys = CreateKeys();
            var serialNo = Client.GenSerialNo();
            var license = CreateLicense(serialNo, keys.PrivateKey);
            var directory = Path.Combine(Path.GetTempPath(), "underdog-verify-" + Guid.NewGuid().ToString("N"));
            var licensePath = Path.Combine(directory, "license.lic");
            var statePath = Path.Combine(directory, "lastverify.state");

            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(licensePath, license);

                var result = Client.VerifyAndUpdate(license, keys.PublicKey, licensePath, statePath);

                Assert.True(result.IsValid, result.ToDisplayString());
                Assert.True(File.Exists(statePath));
                Assert.NotEqual(license, File.ReadAllText(licensePath));
                Assert.NotNull(VerifyStateStore.Load(statePath));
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
        public void VerifyAndUpdate_RejectsFutureState()
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                return;
            }

            var keys = CreateKeys();
            var serialNo = Client.GenSerialNo();
            var license = CreateLicense(serialNo, keys.PrivateKey);
            var directory = Path.Combine(Path.GetTempPath(), "underdog-verify-" + Guid.NewGuid().ToString("N"));
            var licensePath = Path.Combine(directory, "license.lic");
            var statePath = Path.Combine(directory, "lastverify.state");

            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(licensePath, license);
                VerifyStateStore.Save(statePath, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600);

                var result = Client.VerifyAndUpdate(license, keys.PublicKey, licensePath, statePath);

                Assert.False(result.IsValid);
                Assert.Contains("系统时间早于上次验证时间", result.Error ?? string.Empty);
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
        public void GenLicense_StressTest()
        {
            var provider = CreateDefaultProvider();
            var serialNo = GenerateSerialNo(HardwareOptions.Default, provider);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            for (var i = 0; i < 50; i++)
            {
                var keys = CreateKeys();
                var license = Signer.GenLicenseCore(serialNo, keys.PrivateKey, now - 3600, now + 3600);
                Assert.False(string.IsNullOrEmpty(license));

                var result = Client.VerifyLicenseDetailCore(license, keys.PublicKey, provider);
                Assert.True(result.IsValid, result.ToDisplayString());
            }
        }

        [Fact]
        public void RsaSignature_MatchesNetCoreEncryptOutput()
        {
            var keys = CreateKeys();
            using var rsa = RSA.Create();
            rsa.ImportFromPem(keys.PrivateKey);

            var legacyKey = NETCore.Encrypt.EncryptProvider.CreateRsaKey(rsa, includePrivate: true);
            var legacySign = NETCore.Encrypt.EncryptProvider.RSASign("serial-no", legacyKey.PrivateKey);
            var standardSign = Convert.ToBase64String(
                rsa.SignData(
                    Encoding.UTF8.GetBytes("serial-no"),
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1));

            Assert.Equal(legacySign, standardSign);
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

        private static string CreateLicense(
            string serialNo,
            string privateKey,
            long? start = null,
            long? end = null)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var license = Signer.GenLicense(
                serialNo,
                privateKey,
                start ?? now - 3600,
                end ?? now + 3600);
            Assert.False(string.IsNullOrEmpty(license));
            return license;
        }

        private static LicenseVerificationResult Verify(
            string license,
            string publicKey,
            FakeHardwareProvider provider)
            => Client.VerifyLicenseDetailCore(license, publicKey, provider);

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
