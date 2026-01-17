using System.ComponentModel.DataAnnotations;

namespace LLMAssessment.Models.Configuration;

/// <summary>
///     补题处理器配置。
///     控制上游超时与瞬时失败重试策略。
/// </summary>
public class RefillDispatcherOptions
{
    /// <summary>
    ///     单次生成任务的超时间（秒）。
    ///     <para>
    ///         如果 LLM 在此时间内未响应，调度器将强制释放信号量槽位并记录超时。
    ///         防止因上游服务挂起导致整个补题队列死锁。
    ///         默认值：45秒。
    ///     </para>
    /// </summary>
    [Range(5, 300, ErrorMessage = "超时时间建议在 5 到 300 秒之间")]
    public int UpstreamTimeoutSeconds { get; set; } = 45;

    /// <summary>
    ///     上游瞬时失败的最大重试次数（不含语义降级）。
    ///     默认：2。
    /// </summary>
    [Range(0, 10, ErrorMessage = "瞬时失败最大重试次数建议在 0 到 10 之间")]
    public int TransientMaxRetries { get; set; } = 2;

    /// <summary>
    ///     指数退避的基础延迟（毫秒）。
    ///     默认：200ms。
    /// </summary>
    [Range(10, 60000, ErrorMessage = "基础延迟必须在 10 到 60000 毫秒之间")]
    public int TransientBaseDelayMs { get; set; } = 200;

    /// <summary>
    ///     指数退避的最大延迟（毫秒）。
    ///     默认：2000ms。
    /// </summary>
    [Range(10, 60000, ErrorMessage = "最大延迟必须在 10 到 60000 毫秒之间")]
    public int TransientMaxDelayMs { get; set; } = 2000;

    /// <summary>
    ///     是否启用 jitter（随机扰动），避免羊群效应。
    ///     默认：启用。
    /// </summary>
    public bool EnableTransientJitter { get; set; } = true;
}