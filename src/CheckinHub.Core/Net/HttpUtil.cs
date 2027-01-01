using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using CheckinHub.Core.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CheckinHub.Core.Net;

public sealed class ApiResponse
{
    private JsonNode? _json;
    private bool _parsed;

    public int StatusCode { get; init; }

    public string Body { get; init; } = string.Empty;

    public Dictionary<string, string> Cookies { get; init; } = new();

    /// <summary>全部响应头（大小写不敏感），用于读取 X-Rpc-Aigis 等风控验证头。</summary>
    public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>响应头 Date（部分接口用它校准本地时钟，例如森空岛签名）。</summary>
    public DateTimeOffset? ServerDate { get; init; }

    public string Header(string name)
        => Headers.TryGetValue(name, out var value) ? value : string.Empty;

    public bool HttpOk => StatusCode is >= 200 and < 300;

    public JsonNode? Json
    {
        get
        {
            if (_parsed)
                return _json;
            _parsed = true;
            try
            {
                _json = string.IsNullOrWhiteSpace(Body) ? null : JsonNode.Parse(Body);
            }
            catch
            {
                _json = null;
            }

            return _json;
        }
    }

    public int RetCode => Json?["retcode"]?.GetValue<int>() ?? -1;

    public int Code => Json?["code"]?.GetValue<int>() ?? -1;

    public string Message =>
        Json?["message"]?.GetValue<string>()
        ?? Json?["msg"]?.GetValue<string>()
        ?? string.Empty;
}

/// <summary>统一的 HTTP 访问入口：自动 gzip 解压、禁用自动 Cookie、抓取 Set-Cookie。</summary>
public static class HttpUtil
{
    public static readonly HttpClient Client = CreateClient();

    public const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    /// <summary>
    /// 可选的脱敏请求摘要观察者（由 Android 启动时接到 StructuredDiagnostics.OnHttpTrace）。
    /// 只给出 ApiTrace：不含查询串、请求/响应头值、Cookie、令牌、响应正文或 UID；观察者异常绝不影响请求。
    /// </summary>
    public static Action<ApiTrace>? TraceSink { get; set; }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(40) };
    }

    public static async Task<ApiResponse> SendAsync(
        HttpMethod method,
        string url,
        IReadOnlyDictionary<string, string>? headers = null,
        string? jsonBody = null,
        string? formBody = null,
        string? rawBody = null,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(method, url);
        if (headers != null)
        {
            foreach (var (key, value) in headers)
            {
                if (string.IsNullOrEmpty(value))
                    continue;
                if (!request.Headers.TryAddWithoutValidation(key, value))
                    request.Content?.Headers.TryAddWithoutValidation(key, value);
            }
        }

        if (jsonBody != null)
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        else if (formBody != null)
            request.Content = new StringContent(formBody, Encoding.UTF8, "application/x-www-form-urlencoded");
        else if (rawBody != null)
            request.Content = new StringContent(rawBody, Encoding.UTF8, "text/plain");

        var startedAt = Stopwatch.GetTimestamp();
        HttpResponseMessage response;
        try
        {
            response = await SendWithNetworkErrorsAsync(request, url, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            EmitTrace(ApiTrace.ForNetworkError(method, url, ElapsedMs(startedAt), ex));
            throw;
        }

        using var scopedResponse = response;
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var text = DecodeBody(bytes, response.Content.Headers.ContentEncoding);

        var responseHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in response.Headers)
            responseHeaders[header.Key] = string.Join(", ", header.Value);
        foreach (var header in response.Content.Headers)
        {
            if (!responseHeaders.ContainsKey(header.Key))
                responseHeaders[header.Key] = string.Join(", ", header.Value);
        }

        var cookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            foreach (var raw in setCookies)
            {
                var pair = raw.Split(';', 2)[0];
                var idx = pair.IndexOf('=');
                if (idx <= 0)
                    continue;
                var name = pair[..idx].Trim();
                var value = pair[(idx + 1)..].Trim();
                if (name.Length > 0)
                    cookies[name] = value;
            }
        }

        EmitTrace(ApiTrace.ForResponse(method, url, (int)response.StatusCode, ElapsedMs(startedAt), responseHeaders, text));

        return new ApiResponse
        {
            StatusCode = (int)response.StatusCode,
            Body = text,
            Cookies = cookies,
            Headers = responseHeaders,
            ServerDate = response.Headers.Date,
        };
    }

    private static long ElapsedMs(long startedAt)
        => (long)Math.Round((Stopwatch.GetTimestamp() - startedAt) * 1000.0 / Stopwatch.Frequency);

    private static void EmitTrace(ApiTrace trace)
    {
        try
        {
            TraceSink?.Invoke(trace);
        }
        catch
        {
            // 诊断绝不能影响正常请求
        }
    }

    private static async Task<HttpResponseMessage> SendWithNetworkErrorsAsync(
        HttpRequestMessage request, string url, CancellationToken cancellationToken)
    {
        var host = new Uri(url).Host;
        try
        {
            return await Client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException($"请求超时：{host} 无响应，请检查网络后重试");
        }
        catch (HttpRequestException ex)
        {
            throw new HttpRequestException(DescribeNetworkError(ex, host), ex);
        }
    }

    private static string DescribeNetworkError(HttpRequestException ex, string host)
    {
        var socket = ex.InnerException as SocketException
                     ?? ex.InnerException?.InnerException as SocketException;
        if (socket != null)
        {
            return socket.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain =>
                    $"无法解析域名 {host}，请检查网络或 DNS 设置",
                SocketError.ConnectionRefused =>
                    $"连接 {host} 被拒绝，请检查代理 / 防火墙设置",
                _ => $"连接 {host} 失败：{socket.Message}",
            };
        }

        return $"请求 {host} 失败：{ex.Message}";
    }

    private static string DecodeBody(byte[] bytes, ICollection<string> encodings)
    {
        if (encodings.Count > 0 && encodings.Any(e => e.Contains("gzip", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                using var input = new MemoryStream(bytes);
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                gzip.CopyTo(output);
                bytes = output.ToArray();
            }
            catch
            {
                // 服务器声明的编码与实际不符时直接按原文处理
            }
        }

        return Encoding.UTF8.GetString(bytes);
    }

    public static Task<ApiResponse> PostJsonAsync(
        string url,
        string jsonBody,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
        => SendAsync(HttpMethod.Post, url, headers, jsonBody: jsonBody, cancellationToken: cancellationToken);

    public static Task<ApiResponse> GetAsync(
        string url,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
        => SendAsync(HttpMethod.Get, url, headers, cancellationToken: cancellationToken);

    public static string CompactJson(object? value)
        => value == null ? "{}" : JsonSerializer.Serialize(value);
}
