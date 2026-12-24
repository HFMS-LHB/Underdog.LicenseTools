using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Maui.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

/// <summary>
/// 最小 WebDAV 客户端：支持 MKCOL / PUT / PROPFIND / GET / DELETE。
/// 兼容旧版 v1（license-keys-*.json）与新版 v2 全量工作区备份（license-workspace-*.v2.json）。
/// </summary>
public sealed class WebDavBackupService : IWebDavBackupService, IDisposable
{
    private const string BackupFilePrefix = "license-keys-";
    private const string BackupFileSuffix = ".json";
    private const string WorkspaceBackupFilePrefix = "license-workspace-";
    private const string WorkspaceBackupFileSuffix = ".v2.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private const string PropFindBody =
        """
        <?xml version="1.0" encoding="utf-8"?>
        <d:propfind xmlns:d="DAV:">
          <d:prop>
            <d:getlastmodified />
            <d:resourcetype />
          </d:prop>
        </d:propfind>
        """;

    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WebDavBackupService()
        : this(CreateDefaultClient(), ownsClient: true)
    {
    }

    internal WebDavBackupService(HttpClient httpClient, bool ownsClient = false)
    {
        _httpClient = httpClient;
        _ownsClient = ownsClient;
    }

    /// <summary>
    /// Android 默认的 AndroidMessageHandler 只允许标准 HTTP 方法，会拒绝 PROPFIND；
    /// 统一使用 SocketsHttpHandler，保证 MKCOL / PROPFIND 可用。
    /// </summary>
    private static HttpClient CreateDefaultClient()
        => new(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

    /// <summary>当前设备来源标识：windows / android。</summary>
    public static string PlatformName
        => OperatingSystem.IsAndroid() ? "android"
            : OperatingSystem.IsWindows() ? "windows"
            : "unknown";

    public static bool IsConfigured(WebDavSettings settings)
        => !string.IsNullOrWhiteSpace(settings.ServerUrl);

    public async Task<WebDavBackupResult> BackupAsync(
        WebDavSettings settings,
        IReadOnlyList<KeyRecord> records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(records);

        if (!TryBuildTargetUris(
                settings.ServerUrl,
                settings.BackupFolder,
                out var serverUri,
                out var backupUri,
                out var folderSegments,
                out _,
                out var error))
        {
            return new WebDavBackupResult(false, error);
        }

        if (records.Count == 0)
        {
            return new WebDavBackupResult(false, "当前没有可备份的密钥记录。");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = DateTimeOffset.Now;
            var fileName = $"{BackupFilePrefix}{PlatformName}-{now:yyyyMMdd-HHmmss}{BackupFileSuffix}";
            var payload = BuildPayload(records, now);

            var ensureError = await EnsureBackupDirectoryAsync(
                serverUri,
                backupUri,
                folderSegments,
                settings,
                cancellationToken);
            if (ensureError != null)
            {
                return ensureError;
            }

            var target = new Uri(backupUri, fileName);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var put = await SendAsync(HttpMethod.Put, target, settings, content, cancellationToken);
            if (!IsSuccess(put))
            {
                return new WebDavBackupResult(false, FormatError("上传备份失败", put), fileName, target);
            }

            return new WebDavBackupResult(true, $"备份成功：{fileName}", fileName, target);
        }
        catch (OperationCanceledException)
        {
            return new WebDavBackupResult(false, "备份超时或已取消，请检查网络和 WebDAV 地址。");
        }
        catch (HttpRequestException ex)
        {
            return new WebDavBackupResult(false, "无法连接 WebDAV：" + ex.Message);
        }
        catch (Exception ex)
        {
            return new WebDavBackupResult(false, "备份失败：" + ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<WebDavTestResult> TestConnectionAsync(
        WebDavSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!TryBuildTargetUris(
                settings.ServerUrl,
                settings.BackupFolder,
                out var serverUri,
                out var backupUri,
                out _,
                out var folderDisplay,
                out var error))
        {
            return new WebDavTestResult(false, error);
        }

        try
        {
            using var response = await SendPropFindAsync(backupUri, "0", settings, cancellationToken);
            if (IsSuccess(response))
            {
                return new WebDavTestResult(true, $"连接成功，备份目录（{folderDisplay}）可访问。");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                using var serverResponse = await SendPropFindAsync(serverUri, "0", settings, cancellationToken);
                return IsSuccess(serverResponse)
                    ? new WebDavTestResult(
                        true,
                        $"连接成功，服务器可访问（备份文件夹“{folderDisplay}”尚未创建，首次备份时会自动创建）。")
                    : new WebDavTestResult(false, FormatError("连接测试失败", serverResponse));
            }

            return new WebDavTestResult(false, FormatError("连接测试失败", response));
        }
        catch (OperationCanceledException)
        {
            return new WebDavTestResult(false, "连接测试超时或已取消。");
        }
        catch (HttpRequestException ex)
        {
            return new WebDavTestResult(false, "无法连接 WebDAV：" + ex.Message);
        }
        catch (Exception ex)
        {
            return new WebDavTestResult(false, "连接测试失败：" + ex.Message);
        }
    }

    public async Task<WebDavListResult> ListBackupsAsync(
        WebDavSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!TryBuildTargetUris(
                settings.ServerUrl,
                settings.BackupFolder,
                out var serverUri,
                out var backupUri,
                out _,
                out var folderDisplay,
                out var error))
        {
            return new WebDavListResult(false, error, Array.Empty<WebDavBackupEntry>());
        }

        try
        {
            using var response = await SendPropFindAsync(backupUri, "1", settings, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                using var serverResponse = await SendPropFindAsync(serverUri, "0", settings, cancellationToken);
                if (IsSuccess(serverResponse))
                {
                    return new WebDavListResult(
                        true,
                        $"备份文件夹“{folderDisplay}”尚未创建，暂无云端备份。",
                        Array.Empty<WebDavBackupEntry>());
                }

                return new WebDavListResult(
                    false,
                    FormatError("获取备份列表失败", serverResponse),
                    Array.Empty<WebDavBackupEntry>());
            }

            if (!IsSuccess(response))
            {
                return new WebDavListResult(
                    false,
                    FormatError("获取备份列表失败", response),
                    Array.Empty<WebDavBackupEntry>());
            }

            var xml = await response.Content.ReadAsStringAsync(cancellationToken);
            var entries = ParsePropFind(xml, backupUri)
                .OrderByDescending(entry => entry.LastModified ?? DateTimeOffset.MinValue)
                .ThenByDescending(entry => entry.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new WebDavListResult(
                true,
                entries.Count == 0 ? "WebDAV 上没有找到备份文件。" : $"找到 {entries.Count} 个备份。",
                entries);
        }
        catch (OperationCanceledException)
        {
            return new WebDavListResult(false, "获取备份列表超时或已取消。", Array.Empty<WebDavBackupEntry>());
        }
        catch (HttpRequestException ex)
        {
            return new WebDavListResult(false, "无法连接 WebDAV：" + ex.Message, Array.Empty<WebDavBackupEntry>());
        }
        catch (Exception ex)
        {
            return new WebDavListResult(false, "获取备份列表失败：" + ex.Message, Array.Empty<WebDavBackupEntry>());
        }
    }

    public async Task<WebDavDownloadResult> DownloadBackupAsync(
        WebDavSettings settings,
        WebDavBackupEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(entry);

        try
        {
            using var response = await SendAsync(HttpMethod.Get, entry.Uri, settings, content: null, cancellationToken);
            if (!IsSuccess(response))
            {
                return new WebDavDownloadResult(false, FormatError("下载备份失败", response));
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var document = ParseBackup(json);
            if (document == null)
            {
                return new WebDavDownloadResult(false, "备份文件格式无法识别。");
            }

            return new WebDavDownloadResult(true, $"已下载 {entry.FileName}。", document);
        }
        catch (OperationCanceledException)
        {
            return new WebDavDownloadResult(false, "下载备份超时或已取消。");
        }
        catch (HttpRequestException ex)
        {
            return new WebDavDownloadResult(false, "无法连接 WebDAV：" + ex.Message);
        }
        catch (Exception ex)
        {
            return new WebDavDownloadResult(false, "下载备份失败：" + ex.Message);
        }
    }

    public async Task<WebDavBackupResult> BackupWorkspaceAsync(
        WebDavSettings settings,
        WorkspaceBackupDocumentV2 document,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(document);

        if (!TryBuildTargetUris(
                settings.ServerUrl,
                settings.BackupFolder,
                out var serverUri,
                out var backupUri,
                out var folderSegments,
                out _,
                out var error))
        {
            return new WebDavBackupResult(false, error);
        }

        if (settings.EncryptBackup && string.IsNullOrWhiteSpace(settings.BackupPassphrase))
        {
            return new WebDavBackupResult(false, "已开启云端加密备份，请先填写备份加密口令后再备份。");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var ensureResult = await EnsureBackupDirectoryAsync(serverUri, backupUri, folderSegments, settings, cancellationToken);
            if (ensureResult != null)
            {
                return ensureResult;
            }

            var now = DateTimeOffset.Now;
            document.Source = PlatformName;
            document.ExportedAtUtc = now.ToUniversalTime();
            var fileName = $"{WorkspaceBackupFilePrefix}{PlatformName}-{now:yyyyMMdd-HHmmss}{WorkspaceBackupFileSuffix}";
            var fileUri = new Uri(backupUri, fileName);

            var payload = WorkspaceBackupCodec.SerializeV2(
                document,
                settings.EncryptBackup ? settings.BackupPassphrase : null);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await SendAsync(HttpMethod.Put, fileUri, settings, content, cancellationToken);

            if (!IsSuccess(response))
            {
                return new WebDavBackupResult(false, FormatError("上传工作区备份失败", response));
            }

            var prunedNote = string.Empty;
            if (settings.MaxRetainedBackups > 0)
            {
                var pruned = await TryPruneOldWorkspaceBackupsAsync(settings, backupUri, settings.MaxRetainedBackups, cancellationToken);
                if (pruned > 0)
                {
                    prunedNote = $"，已按保留策略清理 {pruned} 份旧备份";
                }
            }

            var encTag = settings.EncryptBackup ? "（已 AES-256-GCM 加密）" : "（未加密）";
            return new WebDavBackupResult(
                true,
                $"已上传 v2 工作区备份：{fileName}{encTag}{prunedNote}",
                fileName,
                fileUri);
        }
        catch (OperationCanceledException)
        {
            return new WebDavBackupResult(false, "备份超时或已取消。");
        }
        catch (HttpRequestException ex)
        {
            return new WebDavBackupResult(false, "无法连接 WebDAV：" + ex.Message);
        }
        catch (Exception ex)
        {
            return new WebDavBackupResult(false, "工作区备份失败：" + ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<WebDavRawDownloadResult> DownloadRawBackupAsync(
        WebDavSettings settings,
        WebDavBackupEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(entry);

        try
        {
            using var response = await SendAsync(HttpMethod.Get, entry.Uri, settings, content: null, cancellationToken);
            if (!IsSuccess(response))
            {
                return new WebDavRawDownloadResult(false, FormatError("下载备份失败", response));
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var inspection = WorkspaceBackupCodec.Inspect(json);
            if (inspection.Kind == BackupFormatKind.Unknown)
            {
                return new WebDavRawDownloadResult(false, "备份文件格式无法识别。");
            }

            KeyBackupDocument? legacyDoc = inspection.Kind == BackupFormatKind.LegacyV1Keys
                ? ParseBackup(json)
                : null;

            return new WebDavRawDownloadResult(true, $"已下载 {entry.FileName}。", json, inspection, legacyDoc);
        }
        catch (OperationCanceledException)
        {
            return new WebDavRawDownloadResult(false, "下载备份超时或已取消。");
        }
        catch (HttpRequestException ex)
        {
            return new WebDavRawDownloadResult(false, "无法连接 WebDAV：" + ex.Message);
        }
        catch (Exception ex)
        {
            return new WebDavRawDownloadResult(false, "下载备份失败：" + ex.Message);
        }
    }

    public async Task<WebDavOperationResult> DeleteBackupAsync(
        WebDavSettings settings,
        WebDavBackupEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(entry);

        try
        {
            using var response = await SendAsync(HttpMethod.Delete, entry.Uri, settings, content: null, cancellationToken);
            if (IsSuccess(response) || response.StatusCode == HttpStatusCode.NotFound)
            {
                return new WebDavOperationResult(true, $"已删除云端备份：{entry.FileName}");
            }

            return new WebDavOperationResult(false, FormatError("删除云端备份失败", response));
        }
        catch (OperationCanceledException)
        {
            return new WebDavOperationResult(false, "删除超时或已取消。");
        }
        catch (HttpRequestException ex)
        {
            return new WebDavOperationResult(false, "无法连接 WebDAV：" + ex.Message);
        }
        catch (Exception ex)
        {
            return new WebDavOperationResult(false, "删除失败：" + ex.Message);
        }
    }

    private async Task<int> TryPruneOldWorkspaceBackupsAsync(
        WebDavSettings settings,
        Uri backupUri,
        int maxRetained,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendPropFindAsync(backupUri, "1", settings, cancellationToken);

            if (!IsSuccess(response))
            {
                return 0;
            }

            var xml = await response.Content.ReadAsStringAsync(cancellationToken);
            var workspaceEntries = ParsePropFind(xml, backupUri)
                .Where(e => e.FileName.StartsWith(WorkspaceBackupFilePrefix, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.LastModified ?? DateTimeOffset.MinValue)
                .ThenByDescending(e => e.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (workspaceEntries.Count <= maxRetained)
            {
                return 0;
            }

            var deleted = 0;
            foreach (var stale in workspaceEntries.Skip(maxRetained))
            {
                using var delResp = await SendAsync(HttpMethod.Delete, stale.Uri, settings, content: null, cancellationToken);
                if (IsSuccess(delResp))
                {
                    deleted++;
                }
            }

            return deleted;
        }
        catch
        {
            return 0;
        }
    }

    public void Dispose()
    {
        _gate.Dispose();
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }

    private static string BuildPayload(IReadOnlyList<KeyRecord> records, DateTimeOffset now)
    {
        var document = new KeyBackupDocument
        {
            App = "码上授权",
            Source = PlatformName,
            ExportedAtUtc = now.ToUniversalTime(),
            Records = records
                .Select(record => new KeyRecord
                {
                    Id = record.Id,
                    Name = record.Name,
                    PrivateKey = record.PrivateKey,
                    PublicKey = record.PublicKey,
                })
                .ToList(),
        };

        return JsonSerializer.Serialize(document, JsonOptions);
    }

    private static KeyBackupDocument? ParseBackup(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var document = JsonSerializer.Deserialize<KeyBackupDocument>(json, JsonOptions);
            if (document?.Records is { Count: > 0 })
            {
                return document;
            }
        }
        catch (JsonException)
        {
            // 兼容其它来源导出的“只含记录数组”的 JSON。
        }

        try
        {
            var records = JsonSerializer.Deserialize<List<KeyRecord>>(json, JsonOptions);
            if (records is { Count: > 0 })
            {
                return new KeyBackupDocument
                {
                    Source = string.Empty,
                    ExportedAtUtc = DateTimeOffset.MinValue,
                    Records = records,
                };
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static IEnumerable<WebDavBackupEntry> ParsePropFind(string xml, Uri baseUri)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (Exception)
        {
            yield break;
        }

        XNamespace dav = "DAV:";
        foreach (var response in document.Descendants(dav + "response"))
        {
            var href = response.Element(dav + "href")?.Value;
            if (string.IsNullOrWhiteSpace(href))
            {
                continue;
            }

            if (!Uri.TryCreate(baseUri, href.Trim(), out var uri))
            {
                continue;
            }

            var fileName = Uri.UnescapeDataString(uri.Segments.LastOrDefault() ?? string.Empty).TrimEnd('/');
            var isV1 = fileName.StartsWith(BackupFilePrefix, StringComparison.OrdinalIgnoreCase)
                && fileName.EndsWith(BackupFileSuffix, StringComparison.OrdinalIgnoreCase);
            var isV2 = fileName.StartsWith(WorkspaceBackupFilePrefix, StringComparison.OrdinalIgnoreCase)
                && fileName.EndsWith(WorkspaceBackupFileSuffix, StringComparison.OrdinalIgnoreCase);
            if (!isV1 && !isV2)
            {
                continue;
            }

            DateTimeOffset? lastModified = null;
            var rawLastModified = response.Descendants(dav + "getlastmodified").FirstOrDefault()?.Value;
            if (!string.IsNullOrWhiteSpace(rawLastModified)
                && DateTimeOffset.TryParse(
                    rawLastModified,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out var parsed))
            {
                lastModified = parsed;
            }

            yield return new WebDavBackupEntry(fileName, uri, lastModified);
        }
    }

    private async Task<WebDavBackupResult?> EnsureBackupDirectoryAsync(
        Uri serverUri,
        Uri backupUri,
        IReadOnlyList<string> folderSegments,
        WebDavSettings settings,
        CancellationToken cancellationToken)
    {
        using var mkcol = await SendAsync(
            new HttpMethod("MKCOL"),
            backupUri,
            settings,
            content: null,
            cancellationToken);

        if (IsSuccess(mkcol) || mkcol.StatusCode == HttpStatusCode.MethodNotAllowed)
        {
            return null;
        }

        if (mkcol.StatusCode == HttpStatusCode.Conflict && folderSegments.Count > 1)
        {
            var current = serverUri;
            foreach (var segment in folderSegments)
            {
                current = new Uri(current, Uri.EscapeDataString(segment) + "/");
                using var step = await SendAsync(
                    new HttpMethod("MKCOL"),
                    current,
                    settings,
                    content: null,
                    cancellationToken);

                if (IsSuccess(step) || step.StatusCode == HttpStatusCode.MethodNotAllowed)
                {
                    continue;
                }

                if (step.StatusCode == HttpStatusCode.Conflict)
                {
                    return new WebDavBackupResult(
                        false,
                        $"备份目录不存在，且无法自动创建（HTTP 409）。请先确认 WebDAV 服务器目录存在：{current}");
                }

                return new WebDavBackupResult(false, FormatError("创建备份目录失败", step));
            }

            return null;
        }

        if (mkcol.StatusCode == HttpStatusCode.Conflict)
        {
            return new WebDavBackupResult(
                false,
                $"备份目录不存在，且无法自动创建（HTTP 409）。请先确认 WebDAV 服务器目录存在：{backupUri}");
        }

        return new WebDavBackupResult(false, FormatError("创建备份目录失败", mkcol));
    }

    private async Task<HttpResponseMessage> SendPropFindAsync(
        Uri uri,
        string depth,
        WebDavSettings settings,
        CancellationToken cancellationToken)
    {
        using var body = new StringContent(PropFindBody, Encoding.UTF8, "application/xml");
        var request = BuildRequest(new HttpMethod("PROPFIND"), uri, settings, body);
        request.Headers.TryAddWithoutValidation("Depth", depth);
        return await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        Uri uri,
        WebDavSettings settings,
        HttpContent? content,
        CancellationToken cancellationToken)
    {
        var request = BuildRequest(method, uri, settings, content);
        return await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
    }

    private static HttpRequestMessage BuildRequest(
        HttpMethod method,
        Uri uri,
        WebDavSettings settings,
        HttpContent? content)
    {
        var request = new HttpRequestMessage(method, uri)
        {
            Content = content,
        };

        if (!string.IsNullOrEmpty(settings.UserName) || !string.IsNullOrEmpty(settings.Password))
        {
            var token = Convert.ToBase64String(
                Encoding.UTF8.GetBytes(settings.UserName + ":" + settings.Password));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
        }

        return request;
    }

    public static bool TryBuildBackupDirectoryUri(
        string? serverUrl,
        string? backupFolder,
        out Uri backupUri,
        out string error)
        => TryBuildTargetUris(serverUrl, backupFolder, out _, out backupUri, out _, out _, out error);

    private static bool TryBuildTargetUris(
        string? serverUrl,
        string? backupFolder,
        out Uri serverUri,
        out Uri backupUri,
        out IReadOnlyList<string> folderSegments,
        out string folderDisplay,
        out string error)
    {
        serverUri = null!;
        backupUri = null!;
        folderSegments = Array.Empty<string>();
        folderDisplay = WebDavSettings.DefaultBackupFolder;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(serverUrl))
        {
            error = "请先填写 WebDAV 服务器地址。";
            return false;
        }

        if (!Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            error = "WebDAV 地址必须是 http/https 绝对地址。";
            return false;
        }

        if (!TryParseFolderSegments(backupFolder, out var segments, out error))
        {
            return false;
        }

        var builder = new UriBuilder(parsed)
        {
            Path = parsed.AbsolutePath.TrimEnd('/') + "/",
            Query = string.Empty,
            Fragment = string.Empty,
        };
        serverUri = builder.Uri;

        var current = serverUri;
        foreach (var segment in segments)
        {
            current = new Uri(current, Uri.EscapeDataString(segment) + "/");
        }

        backupUri = current;
        folderSegments = segments;
        folderDisplay = string.Join('/', segments);
        return true;
    }

    private static bool TryParseFolderSegments(string? backupFolder, out List<string> segments, out string error)
    {
        segments = new List<string>();
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(backupFolder))
        {
            segments.Add(WebDavSettings.DefaultBackupFolder);
            return true;
        }

        var normalized = backupFolder.Trim().Replace('\\', '/');
        foreach (var rawSegment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var segment = rawSegment.Trim();
            if (string.IsNullOrEmpty(segment))
            {
                continue;
            }

            if (segment is "." or "..")
            {
                error = "备份文件夹路径不能包含 . 或 ..。";
                return false;
            }

            segments.Add(segment);
        }

        if (segments.Count == 0)
        {
            segments.Add(WebDavSettings.DefaultBackupFolder);
        }

        return true;
    }

    private static bool IsSuccess(HttpResponseMessage response)
        => (int)response.StatusCode is >= 200 and < 300;

    private static string FormatError(string action, HttpResponseMessage response)
    {
        var hint = (int)response.StatusCode switch
        {
            401 => "，认证失败，请检查用户名和密码",
            403 => "，账号没有写入权限",
            404 => "，地址不存在",
            409 => "，父目录不存在或目录冲突",
            507 => "，WebDAV 空间不足",
            _ => string.Empty,
        };

        return $"{action}：HTTP {(int)response.StatusCode} {response.ReasonPhrase}{hint}";
    }
}
