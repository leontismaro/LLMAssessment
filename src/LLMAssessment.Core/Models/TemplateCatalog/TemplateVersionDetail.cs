namespace LLMAssessment.Core.Models.TemplateCatalog;

/// <summary>
///     测评模板版本详情。
/// </summary>
/// <param name="AssessmentVersionId">模板版本主键</param>
/// <param name="AssessmentId">模板业务 ID</param>
/// <param name="Version">模板版本号</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="OwnerType">所有者类型（system/user）</param>
/// <param name="OwnerUserId">用户所有者 ID（system 时可空）</param>
/// <param name="AssessmentDefinition">测评定义</param>
/// <param name="PromptVersionId">关联 Prompt 版本主键</param>
/// <param name="PromptKey">Prompt 键</param>
/// <param name="PromptVersion">Prompt 版本号</param>
/// <param name="IsPublished">是否发布</param>
/// <param name="CreatedAtUtc">创建时间（UTC）</param>
public sealed record TemplateVersionDetail(
    long AssessmentVersionId,
    string AssessmentId,
    string Version,
    string DisplayName,
    string OwnerType,
    string? OwnerUserId,
    AssessmentDefinition AssessmentDefinition,
    long PromptVersionId,
    string PromptKey,
    string PromptVersion,
    bool IsPublished,
    DateTimeOffset CreatedAtUtc);