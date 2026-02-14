namespace LLMAssessment.Core.Models.TemplateCatalog;

/// <summary>
///     模板最新版本摘要（用于列表页）。
/// </summary>
/// <param name="AssessmentVersionId">模板版本主键</param>
/// <param name="AssessmentId">模板业务 ID</param>
/// <param name="Version">模板版本号</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="OwnerType">所有者类型（system/user）</param>
/// <param name="OwnerUserId">用户所有者 ID（system 时可空）</param>
/// <param name="Description">模板描述</param>
/// <param name="PromptKey">Prompt 键</param>
/// <param name="PromptVersion">Prompt 版本号</param>
/// <param name="IsPublished">是否发布</param>
/// <param name="CreatedAtUtc">创建时间（UTC）</param>
public sealed record TemplateVersionSummary(
    long AssessmentVersionId,
    string AssessmentId,
    string Version,
    string DisplayName,
    string OwnerType,
    string? OwnerUserId,
    string Description,
    string PromptKey,
    string PromptVersion,
    bool IsPublished,
    DateTimeOffset CreatedAtUtc);
