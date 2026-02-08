namespace LLMAssessment.Core.Models.SessionRuntime;

/// <summary>
///     建议 checkpoint 记录。
/// </summary>
/// <param name="Checkpoint">题数 checkpoint</param>
/// <param name="Text">建议内容</param>
/// <param name="CreatedAtUtc">创建时间（UTC）</param>
internal readonly record struct SuggestionCheckpoint(int Checkpoint, string Text, DateTimeOffset CreatedAtUtc);