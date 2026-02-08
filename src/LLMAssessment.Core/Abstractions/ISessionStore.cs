using LLMAssessment.Core.Models.SessionPersistence;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     会话状态存储接口：负责快照保存、加载与删除。
/// </summary>
public interface ISessionStore
{
    /// <summary>
    ///     确保会话存储所需表结构存在（幂等）。
    /// </summary>
    Task EnsureSchemaAsync(CancellationToken ct = default);

    /// <summary>
    ///     保存会话快照（同 SessionId 覆盖写）。
    /// </summary>
    Task SaveAsync(SessionSnapshot snapshot, CancellationToken ct = default);

    /// <summary>
    ///     按 SessionId 加载会话快照。
    /// </summary>
    Task<SessionSnapshot?> LoadAsync(string sessionId, CancellationToken ct = default);

    /// <summary>
    ///     删除会话快照。
    /// </summary>
    Task DeleteAsync(string sessionId, CancellationToken ct = default);
}