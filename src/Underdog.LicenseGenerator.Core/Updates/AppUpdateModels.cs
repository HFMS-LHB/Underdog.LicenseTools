using System.Globalization;

namespace Underdog.LicenseGenerator.Core.Updates;

public static class AppUpdatePlatform
{
    public const string WindowsX64 = "windows-x64";
    public const string AndroidArm64 = "android-arm64";
}

public static class AppUpdateConstants
{
    public const string DefaultRepoOwner = "HFMS-LHB";
    public const string DefaultRepoName = "Underdog.LicenseTools";
    public const string DefaultRepoSlug = DefaultRepoOwner + "/" + DefaultRepoName;
    public const string DefaultReleasesPageUrl = "https://github.com/" + DefaultRepoSlug + "/releases";
    public const string DefaultLatestManifestUrl = "https://github.com/" + DefaultRepoSlug + "/releases/latest/download/update-manifest.json";
    public const string DefaultReleasesApiUrl = "https://api.github.com/repos/" + DefaultRepoSlug + "/releases?per_page=15";

    public static readonly TimeSpan DefaultCheckInterval = TimeSpan.FromHours(24);
}

/// <summary>
/// 语义化版本号（兼容 app-v* / v* 前缀及 Windows 4 段版本号，如 3.0.0.0 与 3.0.0 视为相等）。
/// </summary>
public readonly record struct SemanticVersion(
    int Major,
    int Minor,
    int Patch,
    int Revision = 0,
    string? Prerelease = null) : IComparable<SemanticVersion>
{
    public bool IsPrerelease => !string.IsNullOrWhiteSpace(Prerelease);

    public static bool TryParse(string? raw, out SemanticVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var text = raw.Trim();
        if (text.StartsWith("app-v", StringComparison.OrdinalIgnoreCase))
        {
            text = text[5..];
        }
        else if (text.StartsWith("pkg-v", StringComparison.OrdinalIgnoreCase))
        {
            text = text[5..];
        }
        else if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            text = text[1..];
        }

        // 剥离 build metadata（+...）
        var plusIndex = text.IndexOf('+');
        if (plusIndex >= 0)
        {
            text = text[..plusIndex];
        }

        string? prerelease = null;
        var dashIndex = text.IndexOf('-');
        if (dashIndex >= 0)
        {
            prerelease = text[(dashIndex + 1)..].Trim();
            if (string.IsNullOrEmpty(prerelease))
            {
                return false;
            }

            text = text[..dashIndex];
        }

        var parts = text.Split('.', StringSplitOptions.None);
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
        {
            return false;
        }

        var patch = 0;
        var revision = 0;
        if (parts.Length >= 3 && !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out patch))
        {
            return false;
        }

        if (parts.Length == 4 && !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out revision))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, revision, prerelease);
        return true;
    }

    public int CompareTo(SemanticVersion other)
    {
        var cmp = Major.CompareTo(other.Major);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Revision.CompareTo(other.Revision);
        if (cmp != 0)
        {
            return cmp;
        }

        if (!IsPrerelease && !other.IsPrerelease)
        {
            return 0;
        }

        if (!IsPrerelease)
        {
            return 1;
        }

        if (!other.IsPrerelease)
        {
            return -1;
        }

        var leftParts = Prerelease!.Split('.');
        var rightParts = other.Prerelease!.Split('.');
        var count = Math.Min(leftParts.Length, rightParts.Length);
        for (var i = 0; i < count; i++)
        {
            var leftIsNum = int.TryParse(leftParts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var leftNum);
            var rightIsNum = int.TryParse(rightParts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var rightNum);

            if (leftIsNum && rightIsNum)
            {
                cmp = leftNum.CompareTo(rightNum);
            }
            else if (leftIsNum != rightIsNum)
            {
                cmp = leftIsNum ? -1 : 1;
            }
            else
            {
                cmp = string.Compare(leftParts[i], rightParts[i], StringComparison.OrdinalIgnoreCase);
            }

            if (cmp != 0)
            {
                return cmp;
            }
        }

        return leftParts.Length.CompareTo(rightParts.Length);
    }

    public static bool operator >(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) > 0;
    public static bool operator <(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) < 0;
    public static bool operator >=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) >= 0;
    public static bool operator <=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) <= 0;

    public string ToNormalizedString()
    {
        var core = Revision > 0
            ? $"{Major}.{Minor}.{Patch}.{Revision}"
            : $"{Major}.{Minor}.{Patch}";
        return IsPrerelease ? $"{core}-{Prerelease}" : core;
    }

    public override string ToString() => ToNormalizedString();
}

public sealed record AppUpdateAsset(
    string FileName,
    string DownloadUrl,
    long Size,
    string? Sha256);

public sealed record AppUpdateReleaseInfo(
    SemanticVersion Version,
    string Tag,
    DateTimeOffset? PublishedAt,
    string ReleaseUrl,
    string Notes,
    AppUpdateAsset Asset,
    bool FromManifest)
{
    public string VersionText => Version.ToNormalizedString();
}

public enum AppUpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    NoPlatformAsset,
    Failed,
}

public sealed record AppUpdateCheckResult(
    AppUpdateCheckStatus Status,
    SemanticVersion CurrentVersion,
    AppUpdateReleaseInfo? LatestRelease = null,
    string? ErrorMessage = null,
    bool UsedDirectFallback = false)
{
    public bool IsUpdateAvailable => Status == AppUpdateCheckStatus.UpdateAvailable && LatestRelease != null;
}

public sealed record AppUpdateDownloadProgress(
    long BytesReceived,
    long? TotalBytes)
{
    public double? Fraction => TotalBytes is > 0
        ? Math.Clamp((double)BytesReceived / TotalBytes.Value, 0.0, 1.0)
        : null;
}

public sealed record AppUpdateDownloadResult(
    bool Succeeded,
    string? FilePath = null,
    bool ReusedCache = false,
    bool UsedDirectFallback = false,
    bool WasCancelled = false,
    string? ErrorMessage = null);

public sealed class AppUpdateSettings
{
    public bool AutoCheckOnStartup { get; set; } = true;

    public string ProxyPrefix { get; set; } = string.Empty;

    public string? IgnoredVersion { get; set; }

    public DateTimeOffset? LastCheckedUtc { get; set; }
}
