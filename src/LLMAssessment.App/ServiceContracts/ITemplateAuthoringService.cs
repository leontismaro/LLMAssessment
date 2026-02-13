namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     用户模板创建用例服务。
/// </summary>
public interface ITemplateAuthoringService
{
    /// <summary>
    ///     根据草稿创建用户模板版本。
    /// </summary>
    Task<TemplateCreationResult> CreateTemplateAsync(CreateTemplateDraft draft, CancellationToken ct = default);
}
