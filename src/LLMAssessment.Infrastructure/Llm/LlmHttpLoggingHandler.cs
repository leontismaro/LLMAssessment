using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.Infrastructure.Llm;

/// <summary>
///     LLM 请求/响应记录处理器（仅用于调试审查）。
/// </summary>
public sealed class LlmHttpLoggingHandler : DelegatingHandler
{
    private const int DefaultMaxBodyLength = 16_384;

    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly ILogger _logger;
    private readonly int _maxBodyLength;

    public LlmHttpLoggingHandler(ILogger logger, int maxBodyLength = DefaultMaxBodyLength)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _maxBodyLength = maxBodyLength > 0 ? maxBodyLength : DefaultMaxBodyLength;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ApplyPythonFingerprint(request);

        if (!_logger.IsEnabled(LogLevel.Debug))
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        var requestId = Guid.NewGuid().ToString("N");
        await LogRequestAsync(request, requestId, cancellationToken).ConfigureAwait(false);

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await LogResponseAsync(response, requestId, cancellationToken).ConfigureAwait(false);

        return response;
    }

    private async Task LogRequestAsync(
        HttpRequestMessage request,
        string requestId,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await ReadContentAsync(request.Content, cancellationToken).ConfigureAwait(false);
            var headers = BuildHeaderDump(request);
            _logger.LogDebug(
                "LLM Request {RequestId} {Method} {Url} (HTTP/{Version})\nHeaders:\n{Headers}\n{Body}",
                requestId,
                request.Method,
                request.RequestUri,
                request.Version,
                headers,
                body ?? "<empty>");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "记录 LLM 请求体失败。RequestId={RequestId}", requestId);
        }
    }

    private async Task LogResponseAsync(
        HttpResponseMessage response,
        string requestId,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await ReadContentAsync(response.Content, cancellationToken).ConfigureAwait(false);
            _logger.LogDebug(
                "LLM Response {RequestId} {StatusCode}\n{Body}",
                requestId,
                (int)response.StatusCode,
                body ?? "<empty>");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "记录 LLM 响应体失败。RequestId={RequestId}", requestId);
        }
    }

    private async Task<string?> ReadContentAsync(
        HttpContent? content,
        CancellationToken cancellationToken)
    {
        if (content is null)
            return null;

        await content.LoadIntoBufferAsync().ConfigureAwait(false);
        var body = await content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var redacted = RedactSecrets(body);
        var formatted = FormatBody(redacted);
        return Truncate(formatted, _maxBodyLength);
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            return value ?? string.Empty;

        return value[..maxLength] + "...(truncated)";
    }

    private static string RedactSecrets(string value)
    {
        var redacted = Regex.Replace(
            value,
            "\"(api_key|apiKey|authorization|Authorization)\"\\s*:\\s*\".*?\"",
            "\"$1\":\"***\"",
            RegexOptions.IgnoreCase);

        return redacted;
    }

    private static string FormatBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return body ?? string.Empty;

        if (!ShouldPrettyPrintJson())
            return body;

        var trimmed = body.AsSpan().TrimStart();
        if (trimmed.IsEmpty || (trimmed[0] != '{' && trimmed[0] != '['))
            return body;

        try
        {
            using var document = JsonDocument.Parse(body);
            return JsonSerializer.Serialize(document, PrettyJsonOptions);
        }
        catch
        {
            return body;
        }
    }

    private static bool ShouldPrettyPrintJson()
    {
        var format = Environment.GetEnvironmentVariable("LLM_HTTP_LOG_FORMAT");
        return string.Equals(format, "pretty", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     统一请求指纹为 Python requests 风格，减少默认 SDK 指纹差异。
    /// </summary>
    private static void ApplyPythonFingerprint(HttpRequestMessage request)
    {
        request.Headers.UserAgent.Clear();
        request.Headers.UserAgent.ParseAdd("python-requests/2.31.0");

        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("*/*");

        request.Headers.AcceptEncoding.Clear();
        request.Headers.AcceptEncoding.ParseAdd("gzip");
        request.Headers.AcceptEncoding.ParseAdd("deflate");

        RemoveHeader(request.Headers, "Semantic-Kernel-Version");
        RemoveHeader(request.Headers, "openai-beta");
        RemoveHeaderPrefix(request.Headers, "x-stainless-");
    }

    private static void RemoveHeaderPrefix(HttpRequestHeaders headers, string prefix)
    {
        var toRemove = headers
            .Where(header => header.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(header => header.Key)
            .ToArray();

        foreach (var key in toRemove)
            headers.Remove(key);
    }

    private static void RemoveHeader(HttpRequestHeaders headers, string key)
    {
        if (headers.Contains(key))
            headers.Remove(key);
    }

    private static string BuildHeaderDump(HttpRequestMessage request)
    {
        var lines = new List<string>();
        AppendHeaders(lines, request.Headers);

        if (request.Content is not null)
            AppendHeaders(lines, request.Content.Headers);

        return lines.Count == 0 ? "<none>" : string.Join(Environment.NewLine, lines);
    }

    private static void AppendHeaders(
        List<string> lines,
        IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers)
    {
        foreach (var header in headers)
        {
            var value = string.Join(", ", header.Value);
            var safeValue = RedactHeaderValue(header.Key, value);
            lines.Add($"{header.Key}: {safeValue}");
        }
    }

    private static string RedactHeaderValue(string key, string value)
    {
        if (key.Equals("authorization", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("api-key", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("x-api-key", StringComparison.OrdinalIgnoreCase))
            return "***";

        return value;
    }
}
