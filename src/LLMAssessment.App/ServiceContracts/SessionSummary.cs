namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     会话侧栏展示数据。
/// </summary>
public sealed record SessionSummary(
    string SessionId,
    string Title,
    DateTimeOffset LastActiveAtUtc,
    int AnsweredCount
);
