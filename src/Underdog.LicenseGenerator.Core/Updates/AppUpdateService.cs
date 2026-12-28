using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Underdog.LicenseGenerator.Core.Updates;

public interface IAppUpdateService
{
    Task<AppUpdateCheckResult> CheckForUpdateAsync(
        string currentVersionText,
        string platformKey,
        string? proxyPrefix = null,
        CancellationToken cancellationToken = default);

    Task<string?> TryGetVerifiedCachedInstallerAsync(
        AppUpdateReleaseInfo release,
        CancellationToken cancellationToken = default);

    Task<AppUpdateDownloadResult> DownloadUpdateAsync(
        AppUpdateReleaseInfo release,
        string? proxyPrefix = null,
        IProgress<AppUpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    void CleanupObsoleteCache(string? keepFileName = null);
}

/// <summary>
/// 应用内更新核心服务：
/// 1) 优先拉取 update-manifest.json（兼容加速前缀且无 API 限频），旧版本自动回退 GitHub Releases API；
/// 2) 代理请求失败或校验不通过时，自动回退直连 GitHub 重试；
/// 3) 下载到缓存目录并执行 SHA-256（或大小）完整性校验，支持复用已验证缓存与清理旧包。
/// </summary>
public sealed class AppUpdateService : IAppUpdateService
{
    private static readonly TimeSpan MetadataAttemptTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DownloadAttemptTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ProgressReportInterval = TimeSpan.FromMilliseconds(100);

    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;
    private readonly string _manifestUrl;
    private readonly string _releasesApiUrl;
    private readonly string _repoSlug;

    public AppUpdateService(
        string cacheDirectory,
        HttpClient? httpClient = null,
        string manifestUrl = AppUpdateConstants.DefaultLatestManifestUrl,
        string releasesApiUrl = AppUpdateConstants.DefaultReleasesApiUrl,
        string repoSlug = AppUpdateConstants.DefaultRepoSlug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);

        _cacheDirectory = cacheDirectory;
        _manifestUrl = manifestUrl;
        _releasesApiUrl = releasesApiUrl;
        _repoSlug = repoSlug;
        _httpClient = httpClient ?? CreateDefaultHttpClient();
    }

    public static HttpClient CreateDefaultHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        };
        var client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Underdog.LicenseTools", "3.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public async Task<AppUpdateCheckResult> CheckForUpdateAsync(
        string currentVersionText,
        string platformKey,
        string? proxyPrefix = null,
        CancellationToken cancellationToken = default)
    {
        if (!SemanticVersion.TryParse(currentVersionText, out var currentVersion))
        {
            currentVersion = new SemanticVersion(0, 0, 0);
        }

        if (!AppUpdateUrlHelper.TryNormalizeProxyPrefix(proxyPrefix, out var normalizedProxy, out var proxyError))
        {
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.Failed,
                currentVersion,
                ErrorMessage: proxyError ?? "加速前缀格式无效");
        }

        var usedDirectFallback = false;
        string? lastError = null;
        var manifestMissingOnServer = false;

        // 1) 优先拉取 latest/download/update-manifest.json
        var manifestCandidates = AppUpdateUrlHelper.BuildCandidateUrls(_manifestUrl, normalizedProxy);
        var proxyFailed = false;
        foreach (var candidate in manifestCandidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(MetadataAttemptTimeout);

                using var response = await _httpClient.GetAsync(
                    candidate.Url,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutCts.Token).ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    if (candidate.IsProxy)
                    {
                        // 代理返回 404 可能是代理失效或路径不兼容，继续回退直连 GitHub 尝试清单
                        proxyFailed = true;
                        lastError = FormatHttpError(response.StatusCode);
                        continue;
                    }

                    // 直连 GitHub 返回 404 说明历史版本尚无 update-manifest.json，直接回退 GitHub Releases API
                    manifestMissingOnServer = true;
                    break;
                }

                if (!response.IsSuccessStatusCode)
                {
                    if (candidate.IsProxy)
                    {
                        proxyFailed = true;
                    }

                    lastError = FormatHttpError(response.StatusCode);
                    continue;
                }

                var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                var parsed = AppUpdateParser.ParseManifest(body, platformKey, _repoSlug);
                if (parsed == null)
                {
                    if (candidate.IsProxy)
                    {
                        proxyFailed = true;
                    }

                    lastError = "更新清单格式无效";
                    continue;
                }

                usedDirectFallback = proxyFailed && !candidate.IsProxy;
                return BuildCheckResult(currentVersion, parsed, usedDirectFallback);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (candidate.IsProxy)
                {
                    proxyFailed = true;
                }

                lastError = FormatExceptionError(ex);
            }
        }

        // 2) 回退 GitHub Releases API（兼容未产出 manifest 的旧版本，或 manifest 端点临时不可用）
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(MetadataAttemptTimeout);

            using var response = await _httpClient.GetAsync(
                _releasesApiUrl,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var apiError = FormatHttpError(response.StatusCode);
                return new AppUpdateCheckResult(
                    AppUpdateCheckStatus.Failed,
                    currentVersion,
                    ErrorMessage: manifestMissingOnServer ? apiError : (lastError ?? apiError));
            }

            var apiJson = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            var parsedApi = AppUpdateParser.ParseGitHubReleasesApi(apiJson, platformKey, _repoSlug);
            if (parsedApi == null)
            {
                return new AppUpdateCheckResult(
                    AppUpdateCheckStatus.NoPlatformAsset,
                    currentVersion,
                    ErrorMessage: "未找到当前平台安装包");
            }

            var release = parsedApi.Release;
            if (!string.IsNullOrWhiteSpace(parsedApi.Sha256SumsUrl) && string.IsNullOrWhiteSpace(release.Asset.Sha256))
            {
                var sha256 = await TryFetchSha256FromSumsAsync(
                    parsedApi.Sha256SumsUrl,
                    release.Asset.FileName,
                    normalizedProxy,
                    cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(sha256))
                {
                    release = release with { Asset = release.Asset with { Sha256 = sha256 } };
                }
            }

            usedDirectFallback = proxyFailed || !string.IsNullOrEmpty(normalizedProxy);
            return BuildCheckResult(currentVersion, release, usedDirectFallback);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.Failed,
                currentVersion,
                ErrorMessage: manifestMissingOnServer ? FormatExceptionError(ex) : (lastError ?? FormatExceptionError(ex)));
        }
    }

    public async Task<string?> TryGetVerifiedCachedInstallerAsync(
        AppUpdateReleaseInfo release,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);

        var targetPath = GetCacheFilePath(release.Asset.FileName);
        if (!File.Exists(targetPath))
        {
            return null;
        }

        var valid = await VerifyFileIntegrityAsync(targetPath, release.Asset, cancellationToken).ConfigureAwait(false);
        return valid ? targetPath : null;
    }

    public async Task<AppUpdateDownloadResult> DownloadUpdateAsync(
        AppUpdateReleaseInfo release,
        string? proxyPrefix = null,
        IProgress<AppUpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);

        if (!AppUpdateUrlHelper.TryNormalizeProxyPrefix(proxyPrefix, out var normalizedProxy, out var proxyError))
        {
            return new AppUpdateDownloadResult(Succeeded: false, ErrorMessage: proxyError ?? "加速前缀格式无效");
        }

        Directory.CreateDirectory(_cacheDirectory);

        var targetPath = GetCacheFilePath(release.Asset.FileName);
        if (File.Exists(targetPath))
        {
            if (await VerifyFileIntegrityAsync(targetPath, release.Asset, cancellationToken).ConfigureAwait(false))
            {
                var fileLen = new FileInfo(targetPath).Length;
                progress?.Report(new AppUpdateDownloadProgress(fileLen, fileLen));
                return new AppUpdateDownloadResult(
                    Succeeded: true,
                    FilePath: targetPath,
                    ReusedCache: true);
            }

            TryDeleteFile(targetPath);
        }

        CleanupObsoleteCache(keepFileName: release.Asset.FileName);

        var candidates = AppUpdateUrlHelper.BuildCandidateUrls(release.Asset.DownloadUrl, normalizedProxy);
        var proxyFailed = false;
        string? lastError = null;

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var partPath = targetPath + ".part";
            TryDeleteFile(partPath);

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(DownloadAttemptTimeout);

                using var response = await _httpClient.GetAsync(
                    candidate.Url,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutCts.Token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    if (candidate.IsProxy)
                    {
                        proxyFailed = true;
                    }

                    lastError = FormatHttpError(response.StatusCode);
                    continue;
                }

                var totalBytes = response.Content.Headers.ContentLength
                    ?? (release.Asset.Size > 0 ? release.Asset.Size : (long?)null);

                var received = 0L;
                string computedHash;
                progress?.Report(new AppUpdateDownloadProgress(0, totalBytes));

                using (var incrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                await using (var remoteStream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false))
                await using (var fileStream = new FileStream(
                    partPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 81920,
                    useAsync: true))
                {
                    var buffer = new byte[81920];
                    var lastReportTick = Environment.TickCount64;
                    int read;
                    while ((read = await remoteStream.ReadAsync(buffer.AsMemory(0, buffer.Length), timeoutCts.Token).ConfigureAwait(false)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, read), timeoutCts.Token).ConfigureAwait(false);
                        incrementalHash.AppendData(buffer, 0, read);
                        received += read;

                        var nowTick = Environment.TickCount64;
                        if (nowTick - lastReportTick >= (long)ProgressReportInterval.TotalMilliseconds)
                        {
                            progress?.Report(new AppUpdateDownloadProgress(received, totalBytes));
                            lastReportTick = nowTick;
                        }
                    }

                    await fileStream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
                    computedHash = Convert.ToHexStringLower(incrementalHash.GetHashAndReset());
                }

                progress?.Report(new AppUpdateDownloadProgress(received, totalBytes ?? received));

                if (!VerifyDownloadedValues(received, computedHash, release.Asset, out var integrityError))
                {
                    TryDeleteFile(partPath);
                    if (candidate.IsProxy)
                    {
                        proxyFailed = true;
                    }

                    lastError = integrityError;
                    continue;
                }

                File.Move(partPath, targetPath, overwrite: true);
                return new AppUpdateDownloadResult(
                    Succeeded: true,
                    FilePath: targetPath,
                    ReusedCache: false,
                    UsedDirectFallback: proxyFailed && !candidate.IsProxy);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                TryDeleteFile(partPath);
                return new AppUpdateDownloadResult(Succeeded: false, WasCancelled: true, ErrorMessage: "已取消下载");
            }
            catch (Exception ex)
            {
                TryDeleteFile(partPath);
                if (candidate.IsProxy)
                {
                    proxyFailed = true;
                }

                lastError = FormatExceptionError(ex);
            }
        }

        return new AppUpdateDownloadResult(
            Succeeded: false,
            ErrorMessage: lastError ?? "下载安装包失败，请重试");
    }

    public void CleanupObsoleteCache(string? keepFileName = null)
    {
        try
        {
            if (!Directory.Exists(_cacheDirectory))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
            {
                var name = Path.GetFileName(file);
                if (!string.IsNullOrWhiteSpace(keepFileName)
                    && string.Equals(name, keepFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                TryDeleteFile(file);
            }
        }
        catch (Exception)
        {
            // 清理缓存失败不影响主流程。
        }
    }

    public static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    public static async Task<bool> VerifyFileIntegrityAsync(
        string filePath,
        AppUpdateAsset asset,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
        {
            return false;
        }

        var info = new FileInfo(filePath);
        if (info.Length <= 0)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(asset.Sha256))
        {
            var actualHash = await ComputeFileSha256Async(filePath, cancellationToken).ConfigureAwait(false);
            return string.Equals(actualHash, asset.Sha256, StringComparison.OrdinalIgnoreCase);
        }

        return asset.Size <= 0 || info.Length == asset.Size;
    }

    private string GetCacheFilePath(string fileName)
    {
        var safeName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            throw new InvalidOperationException("安装包文件名无效");
        }

        return Path.Combine(_cacheDirectory, safeName);
    }

    private async Task<string?> TryFetchSha256FromSumsAsync(
        string sumsUrl,
        string targetFileName,
        string? normalizedProxy,
        CancellationToken cancellationToken)
    {
        var candidates = AppUpdateUrlHelper.BuildCandidateUrls(sumsUrl, normalizedProxy);
        foreach (var candidate in candidates)
        {
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(MetadataAttemptTimeout);

                using var response = await _httpClient.GetAsync(candidate.Url, timeoutCts.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                var content = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                var hash = AppUpdateParser.ParseSha256Sums(content, targetFileName);
                if (!string.IsNullOrWhiteSpace(hash))
                {
                    return hash;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // 尽力获取 SHA256SUMS.txt，失败则尝试下一个候选或退回大小校验。
            }
        }

        return null;
    }

    private static AppUpdateCheckResult BuildCheckResult(
        SemanticVersion currentVersion,
        AppUpdateReleaseInfo latest,
        bool usedDirectFallback)
    {
        var status = latest.Version > currentVersion
            ? AppUpdateCheckStatus.UpdateAvailable
            : AppUpdateCheckStatus.UpToDate;

        return new AppUpdateCheckResult(
            Status: status,
            CurrentVersion: currentVersion,
            LatestRelease: latest,
            UsedDirectFallback: usedDirectFallback);
    }

    private static bool VerifyDownloadedValues(
        long receivedBytes,
        string computedSha256,
        AppUpdateAsset asset,
        out string? error)
    {
        error = null;
        if (receivedBytes <= 0)
        {
            error = "下载文件为空，请重试";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(asset.Sha256))
        {
            if (!string.Equals(computedSha256, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                error = "安装包校验失败，请重试";
                return false;
            }

            return true;
        }

        if (asset.Size > 0 && receivedBytes != asset.Size)
        {
            error = "安装包下载不完整，请重试";
            return false;
        }

        return true;
    }

    private static string FormatHttpError(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests => "请求受限，请稍后重试",
            HttpStatusCode.NotFound => "未找到可用发布版本",
            >= HttpStatusCode.InternalServerError => "更新服务暂不可用，请重试",
            _ => $"请求失败（{(int)statusCode}）",
        };
    }

    private static string FormatExceptionError(Exception ex)
    {
        return ex switch
        {
            TaskCanceledException or TimeoutException => "请求超时，请检查网络或加速地址",
            HttpRequestException => "网络连接失败，请检查网络",
            IOException => "写入缓存文件失败，请检查存储空间",
            _ => "检查或下载失败，请重试",
        };
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 忽略临时文件删除失败。
        }
    }
}
