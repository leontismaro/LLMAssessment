using LLMAssessment.Models;
using LLMAssessment.Models.Dto;
using LLMAssessment.Models.Enums;

namespace LLMAssessment.Models.SessionRuntime;

/// <summary>
///     会话上下文快照：对外只读视图。
/// </summary>
/// <param name="Plan">会话静态清单</param>
/// <param name="CurrentQuestion">当前展示题目</param>
/// <param name="CurrentPresentedAtUtc">当前题目展示时间（UTC）</param>
/// <param name="AnsweredQuestions">已答题记录快照</param>
/// <param name="Scores">累计分数（按 scoreKey）</param>
/// <param name="QuestionTypeCounts">题型计数</param>
/// <param name="CreatedAtUtc">会话创建时间（UTC）</param>
/// <param name="LastActiveAtUtc">最后活跃时间（UTC）</param>
/// <param name="EndedAtUtc">会话结束时间（UTC）</param>
/// <param name="IssuedQuestionSequence">已展示题目序号（用于恢复后延续题号）</param>
public sealed record ContextSnapshot(
    SessionPlan Plan,
    Question? CurrentQuestion,
    DateTimeOffset? CurrentPresentedAtUtc,
    IReadOnlyList<AnsweredQuestionSnapshot> AnsweredQuestions,
    IReadOnlyDictionary<string, double> Scores,
    IReadOnlyDictionary<QuestionType, int> QuestionTypeCounts,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastActiveAtUtc,
    DateTimeOffset? EndedAtUtc,
    int IssuedQuestionSequence);

/// <summary>
///     已答题记录的快照条目（对外只读）。
/// </summary>
/// <param name="Question">题目</param>
/// <param name="Answer">用户答案</param>
/// <param name="AnsweredAtUtc">作答时间（UTC）</param>
public sealed record AnsweredQuestionSnapshot(
    Question Question,
    UserAnswer Answer,
    DateTime AnsweredAtUtc);
