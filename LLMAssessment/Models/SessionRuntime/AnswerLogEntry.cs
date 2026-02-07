using LLMAssessment.Models;

namespace LLMAssessment.Models.SessionRuntime;

/// <summary>
///     单次作答事实记录（会话内实体）。
/// </summary>
internal sealed class AnswerLogEntry
{
    /// <summary>
    ///     构造作答记录。
    /// </summary>
    /// <param name="id">记录 ID</param>
    /// <param name="question">题目</param>
    /// <param name="answer">用户答案</param>
    /// <param name="presentedAtUtc">题目展示时间（UTC）</param>
    /// <param name="answeredAtUtc">作答时间（UTC）</param>
    /// <param name="elapsedMs">作答耗时（毫秒）</param>
    /// <param name="scoringStatus">评分状态</param>
    /// <param name="feedback">评分反馈</param>
    internal AnswerLogEntry(
        long id,
        Question question,
        UserAnswer answer,
        DateTimeOffset presentedAtUtc,
        DateTimeOffset answeredAtUtc,
        long elapsedMs,
        AnswerScoringStatus scoringStatus = AnswerScoringStatus.None,
        string? feedback = null)
    {
        Id = id;
        Question = question;
        Answer = answer;
        PresentedAtUtc = presentedAtUtc;
        AnsweredAtUtc = answeredAtUtc;
        ElapsedMs = elapsedMs;
        ScoringStatus = scoringStatus;
        Feedback = feedback;
    }

    /// <summary>
    ///     记录 ID。
    /// </summary>
    public long Id { get; }

    /// <summary>
    ///     题目。
    /// </summary>
    public Question Question { get; }

    /// <summary>
    ///     用户答案。
    /// </summary>
    public UserAnswer Answer { get; }

    /// <summary>
    ///     题目展示时间（UTC）。
    /// </summary>
    public DateTimeOffset PresentedAtUtc { get; }

    /// <summary>
    ///     作答时间（UTC）。
    /// </summary>
    public DateTimeOffset AnsweredAtUtc { get; }

    /// <summary>
    ///     作答耗时（毫秒）。
    /// </summary>
    public long ElapsedMs { get; }

    /// <summary>
    ///     当前评分状态。
    /// </summary>
    public AnswerScoringStatus ScoringStatus { get; private set; }

    /// <summary>
    ///     评分反馈。
    /// </summary>
    public string? Feedback { get; private set; }

    /// <summary>
    ///     标记为待 LLM 评分。
    /// </summary>
    internal void MarkPendingLlm()
    {
        ScoringStatus = AnswerScoringStatus.PendingLlm;
    }

    /// <summary>
    ///     标记为已评分。
    /// </summary>
    /// <param name="feedback">评分反馈</param>
    internal void MarkScored(string? feedback)
    {
        ScoringStatus = AnswerScoringStatus.Scored;
        Feedback = feedback;
    }

    /// <summary>
    ///     标记为评分失败。
    /// </summary>
    /// <param name="feedback">失败原因或反馈</param>
    internal void MarkFailed(string? feedback)
    {
        ScoringStatus = AnswerScoringStatus.Failed;
        Feedback = feedback;
    }

    /// <summary>
    ///     标记为不计分。
    /// </summary>
    internal void MarkNotScored()
    {
        ScoringStatus = AnswerScoringStatus.None;
    }
}
