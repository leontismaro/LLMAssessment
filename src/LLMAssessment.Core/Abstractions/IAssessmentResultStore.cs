using LLMAssessment.Core.Models.SessionResults;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     会话测评结果存储接口。
/// </summary>
public interface IAssessmentResultStore
{
    /// <summary>
    ///     确保存储所需表结构存在（幂等）。
    /// </summary>
    Task EnsureSchemaAsync(CancellationToken ct = default);

    /// <summary>
    ///     按 SessionId 读取已存结果。
    /// </summary>
    Task<SessionAssessmentResult?> LoadAsync(string sessionId, CancellationToken ct = default);

    /// <summary>
    ///     保存结果（同 SessionId 覆盖写）。
    /// </summary>
    Task SaveAsync(SessionAssessmentResult result, CancellationToken ct = default);

    /// <summary>
    ///     删除结果。
    /// </summary>
    Task DeleteAsync(string sessionId, CancellationToken ct = default);
}
