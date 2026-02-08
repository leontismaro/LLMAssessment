namespace LLMAssessment.Core.Models.Configuration;

/// <summary>
///     AssessmentSessionManager 的配置选项。
/// </summary>
public class AssessmentSessionManagerOptions
{
    /// <summary>
    ///     会话被认定为“闲置”并可被清理的无操作时间阈值。
    ///     默认值：30分钟。
    /// </summary>
    /// <remarks>
    ///     如果用户在此期间没有任何交互（获取题目或提交答案），
    ///     会话将被后台清理任务强制销毁以释放内存。
    /// </remarks>
    public TimeSpan SessionIdleTimeout { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    ///     后台清理任务执行的频率。
    ///     默认值：5分钟。
    /// </summary>
    /// <remarks>
    ///     这是一个权衡值。频率过高浪费 CPU，频率过低会导致内存释放滞后。
    /// </remarks>
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    ///     允许同时存在的最大活跃会话数。
    ///     默认值：10,000。
    /// </summary>
    /// <remarks>
    ///     用于防止内存耗尽攻击 (DoS)。当达到此限制时，
    ///     CreateNewSessionAsync 应抛出异常或拒绝服务。
    /// </remarks>
    public int MaxActiveSessions { get; set; } = 10000;
}