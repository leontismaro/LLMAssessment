namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     系统模板入口展示数据。
/// </summary>
public sealed record SystemTemplateEntry(
    string TemplateId,
    string DisplayName,
    string Description
);
