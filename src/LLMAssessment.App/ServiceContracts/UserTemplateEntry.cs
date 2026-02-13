namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     用户自定义模板条目。
/// </summary>
public sealed record UserTemplateEntry(
    string TemplateId,
    string DisplayName,
    string Description,
    DateTimeOffset LastUpdatedAtUtc
);
