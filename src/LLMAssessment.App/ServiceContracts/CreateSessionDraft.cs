using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     创建测评会话所需的用户输入草稿。
/// </summary>
public sealed record CreateSessionDraft(
    SystemTemplateEntry Template,
    AssessmentConfig Config,
    UserProfile Profile
);
