using System.Text.Json.Serialization;
using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.Core.Models.Dto;

/// <summary>
///     会话清单 (原 AssessmentSessionContext)。
///     定义了一次测评会话的所有静态不可变元数据。
/// </summary>
/// <param name="SessionId">唯一会话ID</param>
/// <param name="TemplateDefinition">关联的测评模板定义</param>
/// <param name="Config">系统级控制参数</param>
/// <param name="Profile">用户级画像数据</param>
/// <param name="CreatedAtUtc">创建时间 (UTC)</param>
/// <param name="AssessmentVersionId">关联的模板版本主键（可空，用于向后兼容）</param>
/// <param name="PromptVersion">关联的主 Prompt 版本号（可空，用于向后兼容）</param>
public sealed record SessionPlan(
    string SessionId,
    [property: JsonPropertyName("TemplateId")]
    AssessmentDefinition TemplateDefinition,
    AssessmentConfig Config,
    UserProfile Profile,
    DateTime CreatedAtUtc,
    long? AssessmentVersionId = null,
    [property: JsonPropertyName("PromptVersion")]
    string? PromptVersion = null
);
