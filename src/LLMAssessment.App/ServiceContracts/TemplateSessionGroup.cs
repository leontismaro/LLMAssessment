namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     按模板聚合的会话分组。
/// </summary>
public sealed record TemplateSessionGroup(
    string TemplateId,
    string TemplateName,
    IReadOnlyList<SessionSummary> Sessions
)
{
    /// <summary>
    ///     当前分组会话数量。
    /// </summary>
    public int SessionCount => Sessions.Count;
}
