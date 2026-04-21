using System.Text.Json.Serialization;

namespace LLMAssessment.Core.Models.Dto;

/// <summary>
///     结果分析结构化载荷。
/// </summary>
public sealed record ResultAnalysisPayload
{
    /// <summary>
    ///     结果标题。
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    /// <summary>
    ///     结果摘要。
    /// </summary>
    [JsonPropertyName("summary")]
    public string? Summary { get; init; }

    /// <summary>
    ///     通用分区列表。
    /// </summary>
    [JsonPropertyName("sections")]
    public List<ResultSectionPayload>? Sections { get; init; }

    /// <summary>
    ///     原始文本回退内容。
    /// </summary>
    [JsonPropertyName("raw_text")]
    public string? RawText { get; init; }
}

/// <summary>
///     通用分区载荷。
/// </summary>
public sealed record ResultSectionPayload
{
    [JsonPropertyName("key")]
    public string? Key { get; init; }

    [JsonPropertyName("title")]
    public string? Title { get; init; }

    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("text")]
    public string? Text { get; init; }

    [JsonPropertyName("items")]
    public List<string>? Items { get; init; }

    [JsonPropertyName("pairs")]
    public List<ResultKeyValuePayload>? Pairs { get; init; }

    [JsonPropertyName("scores")]
    public List<ResultScorePayload>? Scores { get; init; }
}

/// <summary>
///     键值项载荷。
/// </summary>
public sealed record ResultKeyValuePayload
{
    [JsonPropertyName("key")]
    public string? Key { get; init; }

    [JsonPropertyName("value")]
    public string? Value { get; init; }
}

/// <summary>
///     分数项载荷。
/// </summary>
public sealed record ResultScorePayload
{
    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("value")]
    public double Value { get; init; }
}
