namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     测评会话协调器：负责创建会话、提交答案与会话态查询。
/// </summary>
public interface IAssessmentSessionCoordinator
{
    /// <summary>
    ///     基于向导草稿创建并启动会话，同时预拉取首题。
    /// </summary>
    Task<AssessmentSessionState> StartAsync(CreateSessionDraft draft, CancellationToken ct = default);

    /// <summary>
    ///     提交当前题答案，返回最新会话状态。
    /// </summary>
    Task<AssessmentSessionState> SubmitAnswerAsync(
        IReadOnlyList<string> values,
        CancellationToken ct = default);

    /// <summary>
    ///     尝试读取当前活动会话状态。
    /// </summary>
    bool TryGetState(out AssessmentSessionState? state);

    /// <summary>
    ///     结束并释放会话。
    /// </summary>
    Task CompleteAsync(CancellationToken ct = default);
}
