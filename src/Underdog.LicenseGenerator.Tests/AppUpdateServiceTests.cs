using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Underdog.LicenseGenerator.Core.Updates;

using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class AppUpdateServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public AppUpdateServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "underdog-update-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (Exception)
        {
        }
    }

    [Theory]
    [InlineData("3.0.0", 3, 0, 0, 0, null)]
    [InlineData("v3.1.2", 3, 1, 2, 0, null)]
    [InlineData("app-v3.2.5", 3, 2, 5, 0, null)]
    [InlineData("3.0.0.0", 3, 0, 0, 0, null)]
    [InlineData("v3.1.0-beta.2+build9", 3, 1, 0, 0, "beta.2")]
    public void SemanticVersion_TryParse_HandlesPrefixesAndSegments(
        string raw,
        int major,
        int minor,
        int patch,
        int revision,
        string? prerelease)
    {
        Assert.True(SemanticVersion.TryParse(raw, out var parsed));
        Assert.Equal(major, parsed.Major);
        Assert.Equal(minor, parsed.Minor);
        Assert.Equal(patch, parsed.Patch);
        Assert.Equal(revision, parsed.Revision);
        Assert.Equal(prerelease, parsed.Prerelease);
    }

    [Fact]
    public void SemanticVersion_Comparison_FollowsSemVerAndFourPartEquivalence()
    {
        Assert.True(SemanticVersion.TryParse("3.0.0.0", out var winFourPart));
        Assert.True(SemanticVersion.TryParse("3.0.0", out var threePart));
        Assert.Equal(0, winFourPart.CompareTo(threePart));

        Assert.True(SemanticVersion.TryParse("app-v3.0.1", out var v301));
        Assert.True(SemanticVersion.TryParse("v3.1.0-beta.1", out var beta1));
        Assert.True(SemanticVersion.TryParse("v3.1.0-beta.2", out var beta2));
        Assert.True(SemanticVersion.TryParse("v3.1.0", out var v310));

        Assert.True(v301 > threePart);
        Assert.True(beta1 > v301);
        Assert.True(beta2 > beta1);
        Assert.True(v310 > beta2);
        Assert.True(beta1.IsPrerelease);
        Assert.False(v310.IsPrerelease);
    }

    [Fact]
    public void UrlHelper_NormalizesProxyPrefixAndBuildsFallbackCandidates()
    {
        Assert.True(AppUpdateUrlHelper.TryNormalizeProxyPrefix("  ", out var empty, out var err));
        Assert.Equal(string.Empty, empty);
        Assert.Null(err);

        Assert.True(AppUpdateUrlHelper.TryNormalizeProxyPrefix("https://gh-proxy.com", out var pathProxy, out _));
        Assert.Equal("https://gh-proxy.com/", pathProxy);

        Assert.True(AppUpdateUrlHelper.TryNormalizeProxyPrefix("https://mirror.example.com/?url=", out var queryProxy, out _));
        Assert.Equal("https://mirror.example.com/?url=", queryProxy);

        Assert.False(AppUpdateUrlHelper.TryNormalizeProxyPrefix("ftp://invalid.local", out _, out var invalidErr));
        Assert.False(string.IsNullOrWhiteSpace(invalidErr));

        const string direct = "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.1.0/UnderdogLicenseTools-3.1.0-windows-x64.msix";
        var candidates = AppUpdateUrlHelper.BuildCandidateUrls(direct, "https://gh-proxy.com");
        Assert.Equal(2, candidates.Count);
        Assert.True(candidates[0].IsProxy);
        Assert.Equal("https://gh-proxy.com/" + direct, candidates[0].Url);
        Assert.False(candidates[1].IsProxy);
        Assert.Equal(direct, candidates[1].Url);
    }

    [Fact]
    public void Parser_Manifest_AcceptsValidAndRejectsPrereleaseOrTamperedUrls()
    {
        var validHash = new string('a', 64);
        var manifest = BuildManifestJson(
            version: "3.1.0",
            tag: "app-v3.1.0",
            prerelease: false,
            winUrl: "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.1.0/UnderdogLicenseTools-3.1.0-windows-x64.msix",
            winSha256: validHash,
            winFileName: "UnderdogLicenseTools-3.1.0-windows-x64.msix");

        var parsed = AppUpdateParser.ParseManifest(manifest, AppUpdatePlatform.WindowsX64);
        Assert.NotNull(parsed);
        Assert.Equal("3.1.0", parsed.VersionText);
        Assert.Equal(validHash, parsed.Asset.Sha256);
        Assert.True(parsed.FromManifest);

        // 拒绝 prerelease
        var prereleaseManifest = BuildManifestJson(
            version: "3.2.0-beta.1",
            tag: "app-v3.2.0-beta.1",
            prerelease: true,
            winUrl: "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.2.0-beta.1/UnderdogLicenseTools-3.2.0-beta.1-windows-x64.msix",
            winSha256: validHash,
            winFileName: "UnderdogLicenseTools-3.2.0-beta.1-windows-x64.msix");
        Assert.Null(AppUpdateParser.ParseManifest(prereleaseManifest, AppUpdatePlatform.WindowsX64));

        // 拒绝被篡改到第三方域名的下载链接
        var tamperedUrlManifest = BuildManifestJson(
            version: "3.1.0",
            tag: "app-v3.1.0",
            prerelease: false,
            winUrl: "https://evil.example.com/UnderdogLicenseTools-3.1.0-windows-x64.msix",
            winSha256: validHash,
            winFileName: "UnderdogLicenseTools-3.1.0-windows-x64.msix");
        Assert.Null(AppUpdateParser.ParseManifest(tamperedUrlManifest, AppUpdatePlatform.WindowsX64));

        // 拒绝路径穿越文件名
        var traversalManifest = BuildManifestJson(
            version: "3.1.0",
            tag: "app-v3.1.0",
            prerelease: false,
            winUrl: "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.1.0/UnderdogLicenseTools-3.1.0-windows-x64.msix",
            winSha256: validHash,
            winFileName: "../evil.msix");
        Assert.Null(AppUpdateParser.ParseManifest(traversalManifest, AppUpdatePlatform.WindowsX64));
    }

    [Fact]
    public void Parser_GitHubApi_FiltersDraftAndPrereleaseAndSelectsHighestStablePlatformAsset()
    {
        const string apiJson = """
            [
              {
                "tag_name": "app-v3.3.0-rc.1",
                "draft": false,
                "prerelease": true,
                "html_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/tag/app-v3.3.0-rc.1",
                "assets": [
                  {
                    "name": "UnderdogLicenseTools-3.3.0-rc.1-windows-x64.msix",
                    "browser_download_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.3.0-rc.1/UnderdogLicenseTools-3.3.0-rc.1-windows-x64.msix",
                    "size": 100
                  }
                ]
              },
              {
                "tag_name": "v3.2.0",
                "draft": true,
                "prerelease": false,
                "html_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/tag/v3.2.0",
                "assets": [
                  {
                    "name": "UnderdogLicenseTools-3.2.0-windows-x64.msix",
                    "browser_download_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/v3.2.0/UnderdogLicenseTools-3.2.0-windows-x64.msix",
                    "size": 100
                  }
                ]
              },
              {
                "tag_name": "app-v3.1.2",
                "draft": false,
                "prerelease": false,
                "html_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/tag/app-v3.1.2",
                "body": "修复若干问题",
                "assets": [
                  {
                    "name": "UnderdogLicenseTools-3.1.2-windows-x64.cer",
                    "browser_download_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.1.2/UnderdogLicenseTools-3.1.2-windows-x64.cer",
                    "size": 12
                  },
                  {
                    "name": "UnderdogLicenseTools-3.1.2-windows-x64.msix",
                    "browser_download_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.1.2/UnderdogLicenseTools-3.1.2-windows-x64.msix",
                    "size": 4096
                  },
                  {
                    "name": "UnderdogLicenseTools-3.1.2-android-arm64v8.apk",
                    "browser_download_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.1.2/UnderdogLicenseTools-3.1.2-android-arm64v8.apk",
                    "size": 2048
                  },
                  {
                    "name": "SHA256SUMS.txt",
                    "browser_download_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.1.2/SHA256SUMS.txt",
                    "size": 200
                  }
                ]
              }
            ]
            """;

        var winRelease = AppUpdateParser.ParseGitHubReleasesApi(apiJson, AppUpdatePlatform.WindowsX64);
        Assert.NotNull(winRelease);
        Assert.Equal("3.1.2", winRelease.Release.VersionText);
        Assert.Equal("UnderdogLicenseTools-3.1.2-windows-x64.msix", winRelease.Release.Asset.FileName);
        Assert.Equal("修复若干问题", winRelease.Release.Notes);
        Assert.NotNull(winRelease.Sha256SumsUrl);

        var androidRelease = AppUpdateParser.ParseGitHubReleaseJson(apiJson, AppUpdatePlatform.AndroidArm64);
        Assert.NotNull(androidRelease);
        Assert.Equal("UnderdogLicenseTools-3.1.2-android-arm64v8.apk", androidRelease.Asset.FileName);
    }

    [Fact]
    public void Parser_ThrottleAndIgnorePolicies_WorkAsExpected()
    {
        var now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var settings = new AppUpdateSettings
        {
            AutoCheckOnStartup = true,
            LastCheckedUtc = null,
            IgnoredVersion = "3.1.0",
        };

        Assert.True(AppUpdateParser.ShouldAutoCheck(settings, now));

        settings.LastCheckedUtc = now.AddHours(-23);
        Assert.False(AppUpdateParser.ShouldAutoCheck(settings, now));

        settings.LastCheckedUtc = now.AddHours(-24);
        Assert.True(AppUpdateParser.ShouldAutoCheck(settings, now));

        settings.AutoCheckOnStartup = false;
        Assert.False(AppUpdateParser.ShouldAutoCheck(settings, now));

        Assert.True(AppUpdateParser.IsVersionIgnored(settings, new SemanticVersion(3, 1, 0)));
        Assert.False(AppUpdateParser.IsVersionIgnored(settings, new SemanticVersion(3, 1, 1)));
    }

    [Fact]
    public async Task CheckForUpdate_ProxyFailsThenFallsBackToDirectManifest()
    {
        var hash = new string('b', 64);
        var manifest = BuildManifestJson(
            version: "3.1.0",
            tag: "app-v3.1.0",
            prerelease: false,
            winUrl: "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.1.0/UnderdogLicenseTools-3.1.0-windows-x64.msix",
            winSha256: hash,
            winFileName: "UnderdogLicenseTools-3.1.0-windows-x64.msix");

        var requestedUrls = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            requestedUrls.Add(url);
            if (url.StartsWith("https://bad-proxy.example.com/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.BadGateway);
            }

            if (url == AppUpdateConstants.DefaultLatestManifestUrl)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var service = new AppUpdateService(Path.Combine(_tempRoot, "cache"), http);

        var result = await service.CheckForUpdateAsync("3.0.0", AppUpdatePlatform.WindowsX64, "https://bad-proxy.example.com");

        Assert.Equal(AppUpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.True(result.UsedDirectFallback);
        Assert.NotNull(result.LatestRelease);
        Assert.Equal("3.1.0", result.LatestRelease.VersionText);
        Assert.Equal(2, requestedUrls.Count);
    }

    [Fact]
    public async Task CheckForUpdate_LegacyReleaseWithoutManifest_FallsBackToGitHubApiAndReadsSha256Sums()
    {
        var expectedHash = new string('c', 64);
        const string apiJson = """
            [
              {
                "tag_name": "v3.1.0",
                "draft": false,
                "prerelease": false,
                "html_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/tag/v3.1.0",
                "body": "历史版本回退测试",
                "assets": [
                  {
                    "name": "UnderdogLicenseTools-3.1.0-android-arm64v8.apk",
                    "browser_download_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/v3.1.0/UnderdogLicenseTools-3.1.0-android-arm64v8.apk",
                    "size": 512
                  },
                  {
                    "name": "SHA256SUMS.txt",
                    "browser_download_url": "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/v3.1.0/SHA256SUMS.txt",
                    "size": 120
                  }
                ]
              }
            ]
            """;

        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url == AppUpdateConstants.DefaultLatestManifestUrl)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (url == AppUpdateConstants.DefaultReleasesApiUrl)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(apiJson, Encoding.UTF8, "application/json"),
                };
            }

            if (url.EndsWith("/SHA256SUMS.txt", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{expectedHash}  UnderdogLicenseTools-3.1.0-android-arm64v8.apk\n", Encoding.UTF8),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var service = new AppUpdateService(Path.Combine(_tempRoot, "cache"), http);

        var result = await service.CheckForUpdateAsync("3.0.0", AppUpdatePlatform.AndroidArm64);

        Assert.Equal(AppUpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.NotNull(result.LatestRelease);
        Assert.False(result.LatestRelease.FromManifest);
        Assert.Equal(expectedHash, result.LatestRelease.Asset.Sha256);
    }

    [Fact]
    public async Task DownloadUpdate_VerifiesSha256_FallsBackOnTamperedProxy_AndReusesVerifiedCache()
    {
        var payloadBytes = Encoding.UTF8.GetBytes("fake-msix-installer-payload-content-v3.1.0");
        var corruptedBytes = Encoding.UTF8.GetBytes("tampered-payload-from-bad-mirror");
        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(payloadBytes));

        var directUrl = "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/app-v3.1.0/UnderdogLicenseTools-3.1.0-windows-x64.msix";
        var release = new AppUpdateReleaseInfo(
            Version: new SemanticVersion(3, 1, 0),
            Tag: "app-v3.1.0",
            PublishedAt: DateTimeOffset.UtcNow,
            ReleaseUrl: "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/tag/app-v3.1.0",
            Notes: "notes",
            Asset: new AppUpdateAsset("UnderdogLicenseTools-3.1.0-windows-x64.msix", directUrl, payloadBytes.Length, expectedHash),
            FromManifest: true);

        var cacheDir = Path.Combine(_tempRoot, "updates");
        Directory.CreateDirectory(cacheDir);
        var obsoleteFile = Path.Combine(cacheDir, "UnderdogLicenseTools-3.0.0-windows-x64.msix");
        await File.WriteAllBytesAsync(obsoleteFile, [1, 2, 3]);

        var requestCount = 0;
        var handler = new StubHttpMessageHandler(req =>
        {
            requestCount++;
            var url = req.RequestUri!.ToString();
            if (url.StartsWith("https://tampered-proxy.example.com/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(corruptedBytes),
                };
            }

            if (url == directUrl)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payloadBytes),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var service = new AppUpdateService(cacheDir, http);

        var progressReports = new List<AppUpdateDownloadProgress>();
        var progress = new SynchronousProgress<AppUpdateDownloadProgress>(progressReports.Add);

        // 首次下载：代理返回篡改文件 -> SHA-256 校验失败 -> 自动回退直连 GitHub -> 成功并清理旧缓存
        var first = await service.DownloadUpdateAsync(release, "https://tampered-proxy.example.com", progress);
        Assert.True(first.Succeeded);
        Assert.True(first.UsedDirectFallback);
        Assert.False(first.ReusedCache);
        Assert.NotNull(first.FilePath);
        Assert.True(File.Exists(first.FilePath));
        Assert.False(File.Exists(obsoleteFile));
        Assert.Equal(2, requestCount);
        Assert.NotEmpty(progressReports);
        Assert.Equal(payloadBytes.Length, progressReports[^1].BytesReceived);

        // 二次下载：直接复用已通过 SHA-256 校验的本地缓存，零网络请求
        var second = await service.DownloadUpdateAsync(release, "https://tampered-proxy.example.com");
        Assert.True(second.Succeeded);
        Assert.True(second.ReusedCache);
        Assert.Equal(first.FilePath, second.FilePath);
        Assert.Equal(2, requestCount);
    }

    [Fact]
    public async Task DownloadUpdate_LegacyWithoutSha256_RejectsTruncatedDownload()
    {
        var directUrl = "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/download/v3.1.0/UnderdogLicenseTools-3.1.0-windows-x64.msix";
        var release = new AppUpdateReleaseInfo(
            Version: new SemanticVersion(3, 1, 0),
            Tag: "v3.1.0",
            PublishedAt: DateTimeOffset.UtcNow,
            ReleaseUrl: "https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/tag/v3.1.0",
            Notes: string.Empty,
            Asset: new AppUpdateAsset("UnderdogLicenseTools-3.1.0-windows-x64.msix", directUrl, Size: 1024, Sha256: null),
            FromManifest: false);

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[100]),
        });

        using var http = new HttpClient(handler);
        var cacheDir = Path.Combine(_tempRoot, "truncated-cache");
        var service = new AppUpdateService(cacheDir, http);

        var result = await service.DownloadUpdateAsync(release);
        Assert.False(result.Succeeded);
        Assert.Contains("不完整", result.ErrorMessage);
        Assert.Empty(Directory.GetFiles(cacheDir));
    }

    [Fact]
    public async Task SettingsStore_RoundTripsAndRecoversFromCorruption()
    {
        var path = Path.Combine(_tempRoot, "update-settings.json");
        var store = new AppUpdateSettingsStore(path);

        var defaults = await store.LoadAsync();
        Assert.True(defaults.AutoCheckOnStartup);
        Assert.Equal(string.Empty, defaults.ProxyPrefix);

        var now = new DateTimeOffset(2026, 12, 28, 8, 30, 0, TimeSpan.Zero);
        await store.SaveAsync(new AppUpdateSettings
        {
            AutoCheckOnStartup = false,
            ProxyPrefix = "https://gh-proxy.com/",
            IgnoredVersion = "3.1.0",
            LastCheckedUtc = now,
        });

        var loaded = await store.LoadAsync();
        Assert.False(loaded.AutoCheckOnStartup);
        Assert.Equal("https://gh-proxy.com/", loaded.ProxyPrefix);
        Assert.Equal("3.1.0", loaded.IgnoredVersion);
        Assert.Equal(now, loaded.LastCheckedUtc);

        await File.WriteAllTextAsync(path, "{ corrupted json");
        var recovered = await store.LoadAsync();
        Assert.True(recovered.AutoCheckOnStartup);
        Assert.Equal(string.Empty, recovered.ProxyPrefix);
    }

    private static string BuildManifestJson(
        string version,
        string tag,
        bool prerelease,
        string winUrl,
        string winSha256,
        string winFileName)
    {
        var payload = new
        {
            schemaVersion = 1,
            version,
            tag,
            publishedAt = "2026-12-28T02:00:00Z",
            prerelease,
            releaseUrl = $"https://github.com/HFMS-LHB/Underdog.LicenseTools/releases/tag/{tag}",
            notes = "- 新增应用内检查更新",
            assets = new Dictionary<string, object>
            {
                [AppUpdatePlatform.WindowsX64] = new
                {
                    fileName = winFileName,
                    downloadUrl = winUrl,
                    size = 1024,
                    sha256 = winSha256,
                },
            },
        };
        return JsonSerializer.Serialize(payload);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(responder(request));
        }
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
