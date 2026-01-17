using LLMAssessment.Models;
using LLMAssessment.Models.Dto;
using LLMAssessment.Models.Enums;

namespace LLMAssessment.Abstractions;

// ==========================================
// 1. 接口定义：职责分离
// ==========================================

/// <summary>
///     【前端契约】定义测评会话的公共交互操作。
///     仅暴露用户需要的“读题”和“答题”能力，屏蔽内部队列写操作。
/// </summary>
public interface IAssessmentSession
{
    string SessionId { get; }
    SessionState CurrentState { get; }
    (int answeredCount, int totalCount) Progress { get; }
    DateTime LastAccessedUtc { get; }

    /// <summary>
    ///     获取下一题。若队列为空或会话结束，返回 null。
    /// </summary>
    Task<Question?> GetNextQuestionAsync(CancellationToken ct = default);

    /// <summary>
    ///     提交当前题目的答案。
    /// </summary>
    Task SubmitAnswerAsync(UserAnswer answer, CancellationToken ct = default);

    /// <summary>
    ///     用户主动终止会话。
    /// </summary>
    Task EndSessionAsync(CancellationToken ct = default);

    /// <summary>
    ///     获取上下文快照（用于调试或UI展示）。
    /// </summary>
    Task<(bool success, SessionPulse? snapshot)> TryGetSessionPulseAsync(CancellationToken ct);
}

/// <summary>
///     【后台契约】仅供 Dispatcher 使用的回填通道。
///     继承自 IAssessmentSession 意味着持有 Backchannel 的人也能读状态，
///     但持有 IAssessmentSession 的人无法写入。
/// </summary>
public interface IAssessmentSessionBackchannel
    : IAssessmentSession
{
    /// <summary>
    ///     注入题目到内部队列。
    /// </summary>
    /// <param name="questions">生成的题目列表</param>
    /// <returns>实际入队的数量</returns>
    int EnqueueQuestions(IEnumerable<Question> questions);
}