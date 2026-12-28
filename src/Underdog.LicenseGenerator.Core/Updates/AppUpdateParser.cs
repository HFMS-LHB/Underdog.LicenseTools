using System.Text.Json;

namespace Underdog.LicenseGenerator.Core.Updates;

internal sealed record ParsedApiRelease(
    AppUpdateReleaseInfo Release,
    string? Sha256SumsUrl);

/// <summary>
/// 更新清单（update-manifest.json）、GitHub Releases API 与 SHA256SUMS.txt 解析，以及检查策略判断。
/// </summary>
public static class AppUpdateParser
{
    public static AppUpdateReleaseInfo? ParseManifest(
        string json,
        string platformKey,
        string repoSlug = AppUpdateConstants.DefaultRepoSlug)
    {
        if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(platformKey))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (TryGetBool(root, "prerelease") == true)
            {
                return null;
            }

            var versionRaw = TryGetString(root, "version");
            var tag = TryGetString(root, "tag") ?? string.Empty;
            if (!SemanticVersion.TryParse(versionRaw ?? tag, out var version) || version.IsPrerelease)
            {
                return null;
            }

            if (!root.TryGetProperty("assets", out var assetsElement) || assetsElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!assetsElement.TryGetProperty(platformKey, out var assetElement) || assetElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var fileName = TryGetString(assetElement, "fileName");
            var downloadUrl = TryGetString(assetElement, "downloadUrl");
            var size = TryGetInt64(assetElement, "size") ?? 0;
            var sha256 = NormalizeSha256(TryGetString(assetElement, "sha256"));

            if (!IsSafePlatformFileName(fileName, platformKey)
                || !AppUpdateUrlHelper.IsTrustedGitHubDownloadUrl(downloadUrl, repoSlug))
            {
                return null;
            }

            var releaseUrl = TryGetString(root, "releaseUrl");
            if (!AppUpdateUrlHelper.IsTrustedGitHubReleaseUrl(releaseUrl, repoSlug))
            {
                releaseUrl = string.IsNullOrWhiteSpace(tag)
                    ? $"https://github.com/{repoSlug}/releases"
                    : $"https://github.com/{repoSlug}/releases/tag/{Uri.EscapeDataString(tag)}";
            }

            DateTimeOffset? publishedAt = null;
            var publishedRaw = TryGetString(root, "publishedAt");
            if (!string.IsNullOrWhiteSpace(publishedRaw)
                && DateTimeOffset.TryParse(publishedRaw, out var parsedDate))
            {
                publishedAt = parsedDate;
            }

            var notes = (TryGetString(root, "notes") ?? string.Empty).Trim();

            return new AppUpdateReleaseInfo(
                Version: version,
                Tag: string.IsNullOrWhiteSpace(tag) ? $"v{version.ToNormalizedString()}" : tag,
                PublishedAt: publishedAt,
                ReleaseUrl: releaseUrl!,
                Notes: notes,
                Asset: new AppUpdateAsset(fileName!, downloadUrl!, Math.Max(0, size), sha256),
                FromManifest: true);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static ParsedApiRelease? ParseGitHubReleasesApi(
        string json,
        string platformKey,
        string repoSlug = AppUpdateConstants.DefaultRepoSlug)
    {
        if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(platformKey))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            ParsedApiRelease? best = null;
            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in root.EnumerateArray())
                {
                    var parsed = ParseSingleGitHubRelease(item, platformKey, repoSlug);
                    if (parsed != null && (best == null || parsed.Release.Version > best.Release.Version))
                    {
                        best = parsed;
                    }
                }
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                best = ParseSingleGitHubRelease(root, platformKey, repoSlug);
            }

            return best;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static AppUpdateReleaseInfo? ParseGitHubReleaseJson(
        string json,
        string platformKey,
        string repoSlug = AppUpdateConstants.DefaultRepoSlug)
        => ParseGitHubReleasesApi(json, platformKey, repoSlug)?.Release;

    public static string? ParseSha256Sums(string content, string fileName)
    {
        if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length < 66 || line.StartsWith('#'))
            {
                continue;
            }

            var splitIdx = line.IndexOfAny([' ', '\t']);
            if (splitIdx != 64)
            {
                continue;
            }

            var hash = NormalizeSha256(line[..64]);
            if (hash == null)
            {
                continue;
            }

            var namePart = line[64..].Trim().TrimStart('*');
            if (string.Equals(Path.GetFileName(namePart), fileName, StringComparison.OrdinalIgnoreCase))
            {
                return hash;
            }
        }

        return null;
    }

    public static bool ShouldAutoCheck(
        AppUpdateSettings settings,
        DateTimeOffset utcNow,
        TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.AutoCheckOnStartup)
        {
            return false;
        }

        if (settings.LastCheckedUtc is not { } lastChecked)
        {
            return true;
        }

        var effectiveInterval = interval ?? AppUpdateConstants.DefaultCheckInterval;
        return utcNow - lastChecked >= effectiveInterval;
    }

    public static bool IsVersionIgnored(AppUpdateSettings settings, SemanticVersion candidate)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(settings.IgnoredVersion))
        {
            return false;
        }

        return SemanticVersion.TryParse(settings.IgnoredVersion, out var ignored)
            && ignored.CompareTo(candidate) == 0;
    }

    internal static string? NormalizeSha256(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length != 64)
        {
            return null;
        }

        foreach (var ch in trimmed)
        {
            var isHex = (ch >= '0' && ch <= '9')
                || (ch >= 'a' && ch <= 'f')
                || (ch >= 'A' && ch <= 'F');
            if (!isHex)
            {
                return null;
            }
        }

        return trimmed.ToLowerInvariant();
    }

    internal static bool IsSafePlatformFileName(string? fileName, string platformKey)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal))
        {
            return false;
        }

        return platformKey switch
        {
            AppUpdatePlatform.WindowsX64 => fileName.EndsWith(".msix", StringComparison.OrdinalIgnoreCase),
            AppUpdatePlatform.AndroidArm64 => fileName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static ParsedApiRelease? ParseSingleGitHubRelease(
        JsonElement element,
        string platformKey,
        string repoSlug)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (TryGetBool(element, "draft") == true || TryGetBool(element, "prerelease") == true)
        {
            return null;
        }

        var tag = TryGetString(element, "tag_name");
        if (string.IsNullOrWhiteSpace(tag)
            || !SemanticVersion.TryParse(tag, out var version)
            || version.IsPrerelease)
        {
            return null;
        }

        if (!element.TryGetProperty("assets", out var assetsArray) || assetsArray.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        AppUpdateAsset? matchedAsset = null;
        var matchedScore = -1;
        string? sha256SumsUrl = null;

        foreach (var assetEl in assetsArray.EnumerateArray())
        {
            if (assetEl.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = TryGetString(assetEl, "name");
            var downloadUrl = TryGetString(assetEl, "browser_download_url");
            var size = TryGetInt64(assetEl, "size") ?? 0;
            if (string.IsNullOrWhiteSpace(name) || !AppUpdateUrlHelper.IsTrustedGitHubDownloadUrl(downloadUrl, repoSlug))
            {
                continue;
            }

            if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                sha256SumsUrl = downloadUrl;
                continue;
            }

            if (!IsSafePlatformFileName(name, platformKey))
            {
                continue;
            }

            var score = ScorePlatformAsset(name, platformKey);
            if (score > matchedScore)
            {
                matchedScore = score;
                matchedAsset = new AppUpdateAsset(name, downloadUrl!, Math.Max(0, size), Sha256: null);
            }
        }

        if (matchedAsset == null)
        {
            return null;
        }

        var releaseUrl = TryGetString(element, "html_url");
        if (!AppUpdateUrlHelper.IsTrustedGitHubReleaseUrl(releaseUrl, repoSlug))
        {
            releaseUrl = $"https://github.com/{repoSlug}/releases/tag/{Uri.EscapeDataString(tag)}";
        }

        DateTimeOffset? publishedAt = null;
        var publishedRaw = TryGetString(element, "published_at");
        if (!string.IsNullOrWhiteSpace(publishedRaw) && DateTimeOffset.TryParse(publishedRaw, out var dt))
        {
            publishedAt = dt;
        }

        var notes = (TryGetString(element, "body") ?? string.Empty).Trim();

        return new ParsedApiRelease(
            new AppUpdateReleaseInfo(
                Version: version,
                Tag: tag,
                PublishedAt: publishedAt,
                ReleaseUrl: releaseUrl!,
                Notes: notes,
                Asset: matchedAsset,
                FromManifest: false),
            sha256SumsUrl);
    }

    private static int ScorePlatformAsset(string fileName, string platformKey)
    {
        var score = 0;
        if (platformKey == AppUpdatePlatform.WindowsX64)
        {
            if (fileName.Contains("windows", StringComparison.OrdinalIgnoreCase))
            {
                score += 2;
            }

            if (fileName.Contains("x64", StringComparison.OrdinalIgnoreCase))
            {
                score += 2;
            }
        }
        else if (platformKey == AppUpdatePlatform.AndroidArm64)
        {
            if (fileName.Contains("android", StringComparison.OrdinalIgnoreCase))
            {
                score += 2;
            }

            if (fileName.Contains("arm64", StringComparison.OrdinalIgnoreCase))
            {
                score += 2;
            }
        }

        return score;
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static bool? TryGetBool(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var prop)
            && (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False)
            ? prop.GetBoolean()
            : null;
    }

    private static long? TryGetInt64(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetInt64(out var value)
            ? value
            : null;
    }
}
