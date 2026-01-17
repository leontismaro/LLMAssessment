using System.ComponentModel.DataAnnotations;

namespace LLMAssessment.Models.Configuration;

/// <summary>
///     通用 LLM 调度器配置。
///     控制通道容量与全局并发上限。
/// </summary>
public sealed class LlmDispatcherOptions
{
    /// <summary>
    ///     高优先级通道容量（互动类任务，如补题/评分）。
    /// </summary>
    [Range(10, 100000, ErrorMessage = "InteractiveChannelCapacity 必须在 10 到 100,000 之间")]
    public int InteractiveChannelCapacity { get; set; } = 1024;

    /// <summary>
    ///     低优先级通道容量（后台类任务，如报告/模板建议）。
    /// </summary>
    [Range(10, 100000, ErrorMessage = "BackgroundChannelCapacity 必须在 10 到 100,000 之间")]
    public int BackgroundChannelCapacity { get; set; } = 1024;

    /// <summary>
    ///     允许同时处理的最大 LLM 任务数量（全局上限）。
    /// </summary>
    [Range(1, 100, ErrorMessage = "MaxConcurrentTickets 必须在 1 到 100 之间")]
    public int MaxConcurrentTickets { get; set; } = 8;
}