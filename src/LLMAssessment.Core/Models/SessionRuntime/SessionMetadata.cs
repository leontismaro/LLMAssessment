namespace LLMAssessment.Core.Models.SessionRuntime;

/// <summary>
///     会话元数据：时间戳与审计字段。
/// </summary>
internal sealed class SessionMetadata
{
    /// <summary>
    ///     会话创建时间（UTC）。
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    /// <summary>
    ///     最后活跃时间（UTC）。
    /// </summary>
    public DateTimeOffset LastActiveAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    /// <summary>
    ///     会话结束时间（UTC）。
    /// </summary>
    public DateTimeOffset? EndedAtUtc { get; private set; }

    /// <summary>
    ///     会话总时长（秒）。
    /// </summary>
    public long TotalElapsedSeconds => (long)(LastActiveAtUtc - CreatedAtUtc).TotalSeconds;

    /// <summary>
    ///     更新最后活跃时间。
    /// </summary>
    /// <param name="nowUtc">当前时间（UTC）</param>
    public void Touch(DateTimeOffset nowUtc)
    {
        LastActiveAtUtc = nowUtc;
    }

    /// <summary>
    ///     标记会话结束。
    /// </summary>
    /// <param name="nowUtc">结束时间（UTC）</param>
    public void End(DateTimeOffset nowUtc)
    {
        EndedAtUtc = nowUtc;
        LastActiveAtUtc = nowUtc;
    }

    /// <summary>
    ///     从持久化快照恢复元数据。
    /// </summary>
    /// <param name="createdAtUtc">创建时间（UTC）</param>
    /// <param name="lastActiveAtUtc">最后活跃时间（UTC）</param>
    /// <param name="endedAtUtc">结束时间（UTC）</param>
    public void Restore(
        DateTimeOffset createdAtUtc,
        DateTimeOffset lastActiveAtUtc,
        DateTimeOffset? endedAtUtc)
    {
        CreatedAtUtc = createdAtUtc;
        LastActiveAtUtc = lastActiveAtUtc;
        EndedAtUtc = endedAtUtc;
    }
}