namespace LLMAssessment.Core.Models.Dto;

/// <summary>
///     文本题评分工作项。
/// </summary>
public sealed record TextScoringWorkItem(
    long AnswerRecordId,
    Question Question,
    UserAnswer Answer,
    DateTimeOffset AnsweredAtUtc,
    long ElapsedMs);
