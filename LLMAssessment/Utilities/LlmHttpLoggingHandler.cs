using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.Utilities;

/// <summary>
///     LLM 请求/响应记录处理器（仅用于调试审查）。
/// </summary>
public sealed class LlmHttpLoggingHandler : DelegatingHandler
{
    private const int DefaultMaxBodyLength = 16_384;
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
            _logger.LogDebug(
                "LLM Request {RequestId} {Method} {Url}\n{Body}",
                requestId,
                request.Method,
                request.RequestUri,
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
        return Truncate(RedactSecrets(body), _maxBodyLength);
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
}
