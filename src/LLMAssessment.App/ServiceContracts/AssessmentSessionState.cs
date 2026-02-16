using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     App 层会话运行态快照。
/// </summary>
public sealed record AssessmentSessionState(
    string SessionId,
    string TemplateId,
    string TemplateName,
    Question? CurrentQuestion,
    int AnsweredCount,
    int TargetQuestionCount,
    SessionState Status,
    bool IsCompleted
);
