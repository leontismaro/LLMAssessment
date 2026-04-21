using System.Text.Json.Serialization;

namespace LLMAssessment.Core.Models.SessionResults;

/// <summary>
///     会话测评结果快照（可持久化）。
/// </summary>
public sealed record SessionAssessmentResult(
    int SchemaVersion,
    string SessionId,
    string TemplateId,
    string Source,
    string Title,
    string Summary,
    IReadOnlyList<ResultSection> Sections,
    string RawText,
    DateTimeOffset GeneratedAtUtc)
{
    [JsonIgnore]
    public bool HasSections => Sections is { Count: > 0 };

    [JsonIgnore]
    public bool HasRawText => !string.IsNullOrWhiteSpace(RawText);

    [JsonIgnore]
    public bool ShowRawTextFallback => !HasSections && HasRawText;
}

/// <summary>
///     通用结果分区。
/// </summary>
public sealed record ResultSection(
    string Key,
    string Title,
    string Type,
    string? Text,
    IReadOnlyList<string>? Items,
    IReadOnlyList<ResultKeyValueItem>? Pairs,
    IReadOnlyList<ResultScoreItem>? Scores)
{
    [JsonIgnore]
    public bool HasText => !string.IsNullOrWhiteSpace(Text);

    [JsonIgnore]
    public bool HasItems => Items is { Count: > 0 };

    [JsonIgnore]
    public bool HasPairs => Pairs is { Count: > 0 };

    [JsonIgnore]
    public bool HasScores => Scores is { Count: > 0 };

    [JsonIgnore]
    public bool IsMarkdown => string.Equals(Type, ResultSectionTypes.Markdown, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsBulletList => string.Equals(Type, ResultSectionTypes.BulletList, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsKeyValue => string.Equals(Type, ResultSectionTypes.KeyValue, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsScoreList => string.Equals(Type, ResultSectionTypes.ScoreList, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsUnknownType => !IsMarkdown && !IsBulletList && !IsKeyValue && !IsScoreList;

    [JsonIgnore]
    public bool ShowText => HasText && (IsMarkdown || IsUnknownType);

    [JsonIgnore]
    public bool ShowItems => HasItems && IsBulletList;

    [JsonIgnore]
    public bool ShowPairs => HasPairs && IsKeyValue;

    [JsonIgnore]
    public bool ShowScores => HasScores && IsScoreList;
}

/// <summary>
///     键值分区项。
/// </summary>
public sealed record ResultKeyValueItem(string Key, string Value);

/// <summary>
///     分数分区项。
/// </summary>
public sealed record ResultScoreItem(string Label, double Value)
{
    [JsonIgnore]
    public string ValueText => Value.ToString("F2");
}

/// <summary>
///     通用结果分区类型。
/// </summary>
public static class ResultSectionTypes
{
    public const string Markdown = "markdown";
    public const string BulletList = "bullet_list";
    public const string KeyValue = "key_value";
    public const string ScoreList = "score_list";
}
