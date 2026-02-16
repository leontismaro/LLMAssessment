using System.Text.Json.Serialization;

namespace LLMAssessment.Core.Models.Dto;

/// <summary>
///     文本题评分结果。
/// </summary>
public sealed record TextScoringResult
{
    /// <summary>
    ///     对应的答题记录 ID。
    /// </summary>
    [JsonPropertyName("answer_record_id")]
    public long AnswerRecordId { get; init; }

    /// <summary>
    ///     计分增量。
    /// </summary>
    [JsonPropertyName("score_delta")]
    public Dictionary<string, double>? ScoreDelta { get; init; }

    /// <summary>
    ///     评分反馈。
    /// </summary>
    [JsonPropertyName("feedback")]
    public string? Feedback { get; init; }

    /// <summary>
    ///     是否评分成功。
    /// </summary>
    [JsonPropertyName("is_successful")]
    public bool IsSuccessful { get; init; } = true;

    /// <summary>
    ///     失败原因。
    /// </summary>
    [JsonPropertyName("error_message")]
    public string? ErrorMessage { get; init; }

    /// <summary>
    ///     构造成功结果。
    /// </summary>
    public static TextScoringResult Success(
        long answerRecordId,
        IReadOnlyDictionary<string, double> scoreDelta,
        string? feedback = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(answerRecordId);
        ArgumentNullException.ThrowIfNull(scoreDelta);

        return new TextScoringResult
        {
            AnswerRecordId = answerRecordId,
            ScoreDelta = new Dictionary<string, double>(scoreDelta, StringComparer.Ordinal),
            Feedback = feedback,
            IsSuccessful = true,
            ErrorMessage = null
        };
    }

    /// <summary>
    ///     构造失败结果。
    /// </summary>
    public static TextScoringResult Failure(long answerRecordId, string? errorMessage)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(answerRecordId);

        return new TextScoringResult
        {
            AnswerRecordId = answerRecordId,
            ScoreDelta = null,
            Feedback = null,
            IsSuccessful = false,
            ErrorMessage = string.IsNullOrWhiteSpace(errorMessage) ? "评分失败。" : errorMessage.Trim()
        };
    }
}
