namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     模板维度规则草稿。
/// </summary>
public sealed record TemplateRuleDraft(
    string Dimension,
    string PositivePoleId,
    string? NegativePoleId
);
