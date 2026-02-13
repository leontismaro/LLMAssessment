namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     创建用户模板的表单草稿。
/// </summary>
public sealed record CreateTemplateDraft(
    string DisplayName,
    string TargetDescription,
    string Instructions,
    IReadOnlyList<TemplatePoleDraft> Poles,
    IReadOnlyList<TemplateRuleDraft> Rules,
    string PromptContent,
    bool IsPublished
);
