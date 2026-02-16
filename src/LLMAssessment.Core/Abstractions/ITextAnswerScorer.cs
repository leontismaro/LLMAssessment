using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.SessionRuntime;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     文本题评分器：将待评分文本答案转换为结构化计分结果。
/// </summary>
public interface ITextAnswerScorer
{
    /// <summary>
    ///     对一批文本题答案执行评分。
    /// </summary>
    /// <param name="snapshot">会话上下文快照</param>
    /// <param name="workItems">待评分项</param>
    /// <param name="ct">取消令牌</param>
    Task<IReadOnlyList<TextScoringResult>> ScoreBatchAsync(
        ContextSnapshot snapshot,
        IReadOnlyList<TextScoringWorkItem> workItems,
        CancellationToken ct = default);
}
