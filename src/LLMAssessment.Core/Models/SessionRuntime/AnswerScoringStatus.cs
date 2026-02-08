namespace LLMAssessment.Core.Models.SessionRuntime;

/// <summary>
///     作答评分状态枚举。
/// </summary>
public enum AnswerScoringStatus
{
    /// <summary>
    ///     未评分。
    /// </summary>
    None = 0,

    /// <summary>
    ///     待 LLM 评分。
    /// </summary>
    PendingLlm = 1,

    /// <summary>
    ///     已评分。
    /// </summary>
    Scored = 2,

    /// <summary>
    ///     评分失败。
    /// </summary>
    Failed = 3
}