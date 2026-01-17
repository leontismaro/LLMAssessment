using LLMAssessment.Models.Enums;

namespace LLMAssessment.Models.Dto;

/// <summary>
///     一个用于在会话和管理器之间传递状态快照。
/// </summary>
/// <param name="SessionId">会话ID。</param>
/// <param name="UserConfig">用户配置。</param>
/// ///
/// <param name="UserProfile">用户快照。</param>
/// <param name="AnswerHistory">只读的答案历史记录视图。</param>
public readonly record struct SessionPulse(
    string SessionId,
    AssessmentConfig UserConfig,
    UserProfile UserProfile,
    IReadOnlyList<(UserAnswer Answer, Question Context)> AnswerHistory);