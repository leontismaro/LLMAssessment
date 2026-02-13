namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     模板创建结果。
/// </summary>
public sealed record TemplateCreationResult(
    long AssessmentVersionId,
    string AssessmentId,
    string Version,
    string DisplayName,
    string Description,
    DateTimeOffset CreatedAtUtc
);
