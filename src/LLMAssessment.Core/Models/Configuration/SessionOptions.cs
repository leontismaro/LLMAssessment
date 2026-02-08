using System.ComponentModel.DataAnnotations;

namespace LLMAssessment.Core.Models.Configuration;

/// <summary>
///     会话内部队列与补题行为的可配置选项。
/// </summary>
public class SessionOptions
{
    /// <summary>
    ///     题目队列容量（Channel 容量）。
    /// </summary>
    [Range(5, 1000, ErrorMessage = "QueueCapacity 建议在 5 到 1000 之间")]
    public int QueueCapacity { get; set; } = 20;

    /// <summary>
    ///     生产者单次拉取题目数量（批量请求）。
    /// </summary>
    [Range(10, 30, ErrorMessage = "BatchSize 建议在 1 0到 30 之间")]
    public int BatchSize { get; set; } = 10;

    /// <summary>
    ///     生产者连续失败后允许的最大重试次数。
    /// </summary>
    [Range(0, 20, ErrorMessage = "ProducerMaxRetries 建议在 0 到 20 之间")]
    public int ProducerMaxRetries { get; set; } = 5;

    /// <summary>
    ///     是否启用工具插件模式（false 表示文本 JSON 模式）。
    /// </summary>
    public bool UsePlugin { get; set; } = true;

    /// <summary>
    ///     生产者指数退避的基础秒数。
    /// </summary>
    [Range(0.1, 60, ErrorMessage = "ProducerBackoffBaseSeconds 建议在 0.1 到 60 之间")]
    public double ProducerBackoffBaseSeconds { get; set; } = 1;

    /// <summary>
    public void ValidateOrThrow()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(QueueCapacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BatchSize);

        if (ProducerMaxRetries < 0)
            throw new ArgumentOutOfRangeException(
                nameof(ProducerMaxRetries),
                $"ProducerMaxRetries 设置无效：ProducerMaxRetries={ProducerMaxRetries}。要求：>= 0");

        if (ProducerBackoffBaseSeconds <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(ProducerBackoffBaseSeconds),
                $"ProducerBackoffBaseSeconds 设置无效：ProducerBackoffBaseSeconds={ProducerBackoffBaseSeconds}。要求：> 0");
    }
}