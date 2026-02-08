using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.Core.Utilities;

/// <summary>
///     JSON 文本提取与解析器。
/// </summary>
public static class JsonPayloadParser
{
    /// <summary>
    ///     尝试从文本中提取 JSON。
    /// </summary>
    /// <param name="content">原始文本内容</param>
    /// <param name="json">提取到的 JSON 字符串</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <returns>成功返回 true，失败返回 false</returns>
    public static bool TryExtractJson(string content, out string json, ILogger? logger = null)
    {
        json = ExtractJsonBlock(content, logger);
        return !string.IsNullOrWhiteSpace(json);
    }

    /// <summary>
    ///     从文本中提取 JSON 块
    /// </summary>
    /// <param name="content">原始文本内容（可能包含 Markdown 代码块或其他文本）</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <returns>提取到的 JSON 字符串，如果未找到返回空字符串</returns>
    /// <remarks>
    ///     提取策略（按优先级）：
    ///     1. ```json ... ``` Markdown 代码块
    ///     2. ``` ... ``` 通用代码块（验证是否为 JSON）
    ///     3. [ ... ] JSON 数组
    ///     4. { ... } JSON 对象
    ///     5. 整个内容作为 JSON
    /// </remarks>
    public static string ExtractJsonBlock(string content, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            logger?.LogWarning("输入内容为空");
            return string.Empty;
        }

        // 策略 1: 提取 ```json ... ``` 代码块
        var jsonBlockMatch = Regex.Match(
            content,
            @"```json\s*([\s\S]*?)\s*```",
            RegexOptions.IgnoreCase);

        if (jsonBlockMatch.Success)
        {
            var extracted = jsonBlockMatch.Groups[1].Value.Trim();
            logger?.LogDebug("从 Markdown json 代码块中提取 JSON，长度: {Length}", extracted.Length);
            return extracted;
        }

        // 策略 2: 提取 ``` ... ``` 通用代码块
        var codeBlockMatch = Regex.Match(
            content,
            @"```\s*([\s\S]*?)\s*```");

        if (codeBlockMatch.Success)
        {
            var extracted = codeBlockMatch.Groups[1].Value.Trim();
            // 验证是否为 JSON 格式
            if (extracted.StartsWith("[") || extracted.StartsWith("{"))
            {
                logger?.LogDebug("从通用代码块中提取 JSON，长度: {Length}", extracted.Length);
                return extracted;
            }
        }

        // 策略 3: 提取 JSON 数组 [ ... ]
        var arrayMatch = Regex.Match(content, @"\[[\s\S]*\]");
        if (arrayMatch.Success)
        {
            logger?.LogDebug("提取 JSON 数组，长度: {Length}", arrayMatch.Value.Length);
            return arrayMatch.Value;
        }

        // 策略 4: 提取 JSON 对象 { ... }
        var objectMatch = Regex.Match(content, @"\{[\s\S]*\}");
        if (objectMatch.Success)
        {
            logger?.LogDebug("提取 JSON 对象，长度: {Length}", objectMatch.Value.Length);
            return objectMatch.Value;
        }

        // 策略 5: 假设整个内容就是 JSON
        var trimmed = content.Trim();
        if (trimmed.StartsWith("[") || trimmed.StartsWith("{"))
        {
            logger?.LogDebug("将整个内容作为 JSON 处理，长度: {Length}", trimmed.Length);
            return trimmed;
        }

        logger?.LogWarning("未能从内容中提取有效的 JSON");
        return string.Empty;
    }

    /// <summary>
    ///     尝试从 JSON 字符串反序列化为指定类型
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <param name="json">JSON 字符串</param>
    /// <param name="result">反序列化结果</param>
    /// <param name="options">JSON 序列化选项（可选）</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <returns>成功返回 true，失败返回 false</returns>
    public static bool TryDeserialize<T>(
        string json,
        out T? result,
        JsonSerializerOptions? options = null,
        ILogger? logger = null)
    {
        result = default;

        if (string.IsNullOrWhiteSpace(json))
        {
            logger?.LogWarning("JSON 字符串为空");
            return false;
        }

        try
        {
            // 使用默认选项（如果未提供）
            options ??= new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                // LLM 输出常见偏差：尾逗号/注释/数字字符串。这里做容错以提升稳定性。
                AllowTrailingCommas = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                NumberHandling = JsonNumberHandling.AllowReadingFromString
            };

            result = JsonSerializer.Deserialize<T>(json, options);

            if (result == null)
            {
                logger?.LogWarning("反序列化结果为 null");
                return false;
            }

            logger?.LogDebug("成功反序列化为类型 {Type}", typeof(T).Name);
            return true;
        }
        catch (JsonException ex)
        {
            logger?.LogError(ex, "JSON 反序列化失败");
            return false;
        }
    }

    /// <summary>
    ///     从文本中提取并解析 JSON（组合方法）
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <param name="content">原始文本内容</param>
    /// <param name="result">解析结果</param>
    /// <param name="options">JSON 序列化选项（可选）</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <returns>成功返回 true，失败返回 false</returns>
    /// <remarks>
    ///     此方法组合了 ExtractJsonBlock 和 TryDeserialize，
    ///     适用于从混合文本中一步提取并解析 JSON
    /// </remarks>
    public static bool TryExtractAndParse<T>(
        string content,
        out T? result,
        JsonSerializerOptions? options = null,
        ILogger? logger = null)
    {
        result = default;

        // 第一步：提取 JSON
        var json = ExtractJsonBlock(content, logger);
        if (string.IsNullOrWhiteSpace(json)) return false;

        // 第二步：反序列化
        return TryDeserialize(json, out result, options, logger);
    }

    /// <summary>
    ///     验证字符串是否为有效的 JSON 格式
    /// </summary>
    /// <param name="content">待验证的字符串</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <returns>有效返回 true，否则返回 false</returns>
    public static bool IsValidJson(string content, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(content)) return false;

        try
        {
            using var document = JsonDocument.Parse(content);
            logger?.LogDebug("JSON 格式验证通过");
            return true;
        }
        catch (JsonException ex)
        {
            logger?.LogDebug(ex, "JSON 格式验证失败");
            return false;
        }
    }

    /// <summary>
    ///     获取默认的 JSON 序列化选项
    /// </summary>
    /// <param name="writeIndented">是否格式化输出（默认 false）</param>
    /// <returns>JSON 序列化选项</returns>
    public static JsonSerializerOptions GetDefaultOptions(bool writeIndented = false)
    {
        return new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = writeIndented,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
    }
}