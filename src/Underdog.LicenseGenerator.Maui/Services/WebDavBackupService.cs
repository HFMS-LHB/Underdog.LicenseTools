using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

using Underdog.LicenseGenerator.Maui.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

/// <summary>
/// 最小 WebDAV 客户端：只做备份需要的 MKCOL / PUT / PROPFIND / GET。
/// 备份文件名格式：license-keys-{windows|android}-{yyyyMMdd-HHmmss}.json。
/// </summary>
public sealed class WebDavBackupService : IWebDavBackupService, IDisposable
{
    private const string BackupFilePrefix = "license-keys-";
    private const string BackupFileSuffix = ".json";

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

        if (!TryBuildBaseUri(settings.ServerUrl, out var baseUri, out var error))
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

            var mkcol = await SendAsync(new HttpMethod("MKCOL"), baseUri, settings, content: null, cancellationToken);
            if (mkcol.StatusCode == HttpStatusCode.Conflict)
            {
                return new WebDavBackupResult(
                    false,
                    $"备份目录不存在，且无法自动创建（HTTP 409）。请先在 WebDAV 上创建目录：{baseUri}");
            }

            if (!IsSuccess(mkcol) && mkcol.StatusCode != HttpStatusCode.MethodNotAllowed)
            {
                return new WebDavBackupResult(false, FormatError("创建备份目录失败", mkcol));
            }

            var target = new Uri(baseUri, fileName);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var put = await SendAsync(HttpMethod.Put, target, settings, content, cancellationToken);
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

        if (!TryBuildBaseUri(settings.ServerUrl, out var baseUri, out var error))
        {
            return new WebDavTestResult(false, error);
        }

        try
        {
            using var body = new StringContent(PropFindBody, Encoding.UTF8, "application/xml");
            var request = BuildRequest(new HttpMethod("PROPFIND"), baseUri, settings, body);
            request.Headers.TryAddWithoutValidation("Depth", "0");

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseContentRead,
                cancellationToken);

            return IsSuccess(response)
                ? new WebDavTestResult(true, "连接成功，WebDAV 目录可访问。")
                : new WebDavTestResult(false, FormatError("连接测试失败", response));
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

        if (!TryBuildBaseUri(settings.ServerUrl, out var baseUri, out var error))
        {
            return new WebDavListResult(false, error, Array.Empty<WebDavBackupEntry>());
        }

        try
        {
            using var body = new StringContent(PropFindBody, Encoding.UTF8, "application/xml");
            var request = BuildRequest(new HttpMethod("PROPFIND"), baseUri, settings, body);
            request.Headers.TryAddWithoutValidation("Depth", "1");

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseContentRead,
                cancellationToken);

            if (!IsSuccess(response))
            {
                return new WebDavListResult(
                    false,
                    FormatError("获取备份列表失败", response),
                    Array.Empty<WebDavBackupEntry>());
            }

            var xml = await response.Content.ReadAsStringAsync(cancellationToken);
            var entries = ParsePropFind(xml, baseUri)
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
            if (!fileName.StartsWith(BackupFilePrefix, StringComparison.OrdinalIgnoreCase)
                || !fileName.EndsWith(BackupFileSuffix, StringComparison.OrdinalIgnoreCase))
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

    private static bool TryBuildBaseUri(string? value, out Uri baseUri, out string error)
    {
        baseUri = null!;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(value))
        {
            error = "请先填写 WebDAV 地址。";
            return false;
        }

        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            error = "WebDAV 地址必须是 http/https 绝对地址。";
            return false;
        }

        var builder = new UriBuilder(parsed)
        {
            Path = parsed.AbsolutePath.TrimEnd('/') + "/",
        };
        baseUri = builder.Uri;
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
