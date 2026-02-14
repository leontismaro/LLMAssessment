using LLMAssessment.Core.Models.TemplateCatalog;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     测评模板目录：管理系统模板与用户模板版本。
/// </summary>
public interface IAssessmentCatalog
{
    /// <summary>
    ///     确保数据库结构与索引存在（幂等）。
    /// </summary>
    Task EnsureSchemaAsync(CancellationToken ct = default);

    /// <summary>
    ///     从系统模板目录执行幂等导入。
    /// </summary>
    Task SeedSystemTemplatesAsync(CancellationToken ct = default);

    /// <summary>
    ///     创建用户自定义模板版本。
    /// </summary>
    Task<long> CreateUserAssessmentVersionAsync(CreateUserTemplateVersionRequest request,
        CancellationToken ct = default);

    /// <summary>
    ///     按版本主键读取模板版本详情。
    /// </summary>
    Task<TemplateVersionDetail?> GetAssessmentVersionAsync(long assessmentVersionId,
        CancellationToken ct = default);

    /// <summary>
    ///     按业务 ID 与版本号读取模板版本详情。
    /// </summary>
    Task<TemplateVersionDetail?> GetAssessmentVersionAsync(
        string assessmentId,
        string version,
        CancellationToken ct = default);

    /// <summary>
    ///     获取系统模板的最新版本摘要列表。
    /// </summary>
    Task<IReadOnlyList<TemplateVersionSummary>> ListSystemTemplateVersionSummariesAsync(
        CancellationToken ct = default);

    /// <summary>
    ///     获取指定用户模板的最新版本摘要列表。
    /// </summary>
    Task<IReadOnlyList<TemplateVersionSummary>> ListUserTemplateVersionSummariesAsync(
        string ownerUserId,
        CancellationToken ct = default);
}
