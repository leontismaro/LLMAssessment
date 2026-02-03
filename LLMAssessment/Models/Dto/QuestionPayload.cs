using System.Collections.Immutable;
using System.Text.Json.Serialization;
using LLMAssessment.Models;
using LLMAssessment.Models.Enums;

namespace LLMAssessment.Models.Dto;

/// <summary>
///     LLM 输出题目的扁平化 DTO。
/// </summary>
public sealed record QuestionPayload
{
    /// <summary>
    ///     题目唯一标识符。
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    ///     题干文本。
    /// </summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }

    /// <summary>
    ///     题目类型。
    /// </summary>
    [JsonPropertyName("type")]
    public QuestionType Type { get; init; }

    /// <summary>
    ///     选项列表（可空）。
    /// </summary>
    [JsonPropertyName("options")]
    public List<QuestionOptionPayload>? Options { get; init; }

    /// <summary>
    ///     多选题最少选项数。
    /// </summary>
    [JsonPropertyName("min_select")]
    public int? MinSelections { get; init; }

    /// <summary>
    ///     多选题最多选项数。
    /// </summary>
    [JsonPropertyName("max_select")]
    public int? MaxSelections { get; init; }

    /// <summary>
    ///     填空题输入框数量。
    /// </summary>
    [JsonPropertyName("slot_count")]
    public int? ExpectedSlotCount { get; init; }

    /// <summary>
    ///     文本题单项最大长度。
    /// </summary>
    [JsonPropertyName("max_len")]
    public int? MaxLength { get; init; }

    /// <summary>
    ///     输入框占位提示。
    /// </summary>
    [JsonPropertyName("placeholder")]
    public string? Placeholder { get; init; }

    /// <summary>
    ///     是否可跳过。
    /// </summary>
    [JsonPropertyName("optional")]
    public bool IsOptional { get; init; }

    /// <summary>
    ///     转换为领域模型。
    /// </summary>
    public Question ToQuestion()
    {
        if (string.IsNullOrWhiteSpace(Id))
            throw new FormatException("题目 Id 不能为空。");

        if (string.IsNullOrWhiteSpace(Text))
            throw new FormatException($"题目 '{Id}' 的文本不能为空。");

        var options = Options is null
            ? ImmutableArray<QuestionOption>.Empty
            : Options.Select(option => option.ToOption()).ToImmutableArray();

        return new Question
        {
            Id = Id,
            Text = Text,
            Type = Type,
            Options = options,
            MinSelections = MinSelections,
            MaxSelections = MaxSelections,
            ExpectedSlotCount = ExpectedSlotCount,
            MaxLength = MaxLength,
            Placeholder = Placeholder,
            IsOptional = IsOptional
        };
    }
}

/// <summary>
///     LLM 输出选项的扁平化 DTO。
/// </summary>
public sealed record QuestionOptionPayload
{
    /// <summary>
    ///     选项唯一标识符。
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    ///     选项文本。
    /// </summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }

    /// <summary>
    ///     计分规则。
    /// </summary>
    [JsonPropertyName("scores")]
    public Dictionary<string, double>? Scores { get; init; }

    /// <summary>
    ///     转换为领域模型。
    /// </summary>
    public QuestionOption ToOption()
    {
        if (string.IsNullOrWhiteSpace(Id))
            throw new FormatException("选项 Id 不能为空。");

        if (string.IsNullOrWhiteSpace(Text))
            throw new FormatException($"选项 '{Id}' 的文本不能为空。");

        var scores = Scores is null
            ? null
            : Scores.ToImmutableDictionary(StringComparer.Ordinal);

        return new QuestionOption(Id, Text, scores);
    }
}
