namespace Underdog.LicenseGenerator.Core.Updates;

public readonly record struct UpdateRequestCandidate(string Url, bool IsProxy);

/// <summary>
/// 加速代理前缀规范化与候选 URL 生成（配置加速前缀时优先走代理，失败自动回退直连 GitHub）。
/// </summary>
public static class AppUpdateUrlHelper
{
    public static bool TryNormalizeProxyPrefix(string? raw, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var trimmed = raw.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            error = "加速前缀需为有效的 http:// 或 https:// 地址";
            return false;
        }

        // 兼容两类主流镜像前缀：
        // 1) 路径前缀：https://gh-proxy.com/  -> https://gh-proxy.com/https://github.com/...
        // 2) 查询参数前缀：https://mirror.example.com/?url= -> https://mirror.example.com/?url=https://github.com/...
        if (!trimmed.EndsWith('/') && !trimmed.EndsWith('='))
        {
            trimmed += "/";
        }

        normalized = trimmed;
        return true;
    }

    public static IReadOnlyList<UpdateRequestCandidate> BuildCandidateUrls(string directUrl, string? proxyPrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directUrl);

        if (!TryNormalizeProxyPrefix(proxyPrefix, out var normalized, out _) || string.IsNullOrEmpty(normalized))
        {
            return [new UpdateRequestCandidate(directUrl, IsProxy: false)];
        }

        var proxiedUrl = normalized + directUrl;
        return
        [
            new UpdateRequestCandidate(proxiedUrl, IsProxy: true),
            new UpdateRequestCandidate(directUrl, IsProxy: false),
        ];
    }

    public static bool IsTrustedGitHubDownloadUrl(string? url, string repoSlug = AppUpdateConstants.DefaultRepoSlug)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var expectedPrefix = $"/{repoSlug}/releases/download/";
        return uri.AbsolutePath.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsTrustedGitHubReleaseUrl(string? url, string repoSlug = AppUpdateConstants.DefaultRepoSlug)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var expectedPrefix = $"/{repoSlug}/releases";
        return uri.AbsolutePath.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase);
    }
}
