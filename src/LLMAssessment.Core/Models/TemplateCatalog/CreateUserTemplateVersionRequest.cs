namespace LLMAssessment.Core.Models.TemplateCatalog;

/// <summary>
///     创建用户模板版本请求。
/// </summary>
/// <param name="OwnerUserId">模板所属用户 ID</param>
/// <param name="AssessmentId">模板业务 ID（如 MBTI_V1_CUSTOM）</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="Version">模板版本号（SemVer）</param>
/// <param name="AssessmentDefinition">测评定义</param>
/// <param name="PromptKey">Prompt 键</param>
/// <param name="PromptVersion">Prompt 版本号（SemVer）</param>
/// <param name="PromptContent">Prompt 正文</param>
/// <param name="IsPublished">是否发布</param>
public sealed record CreateUserTemplateVersionRequest(
    string OwnerUserId,
    string AssessmentId,
    string DisplayName,
    string Version,
    AssessmentDefinition AssessmentDefinition,
    string PromptKey,
    string PromptVersion,
    string PromptContent,
    bool IsPublished = true);