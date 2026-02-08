namespace LLMAssessment.Core.Models.Dto;

/// <summary>
///     表示一次 LLM 调用的结果，封装成功标记与诊断信息。
/// </summary>
public sealed class LlmInvocationResult
{
    /// <summary>
    ///     获取或设置探测是否成功。
    /// </summary>
    public bool IsSuccessful { get; set; }

    /// <summary>
    ///     获取或设置响应耗时（毫秒），失败时为 -1。
    /// </summary>
    public int ResponseTimeMs { get; set; }

    /// <summary>
    ///     获取或设置错误信息，只有在失败时才会填充。
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    ///     获取或设置模型标识，便于探测后记录。
    /// </summary>
    public string? SuccessMessage { get; set; }

    /// <summary>
    ///     获取或成功等级失败为 -1,未填为0
    /// </summary>
    public int SuccessType { get; set; }

    /// <summary>
    ///     生成成功结果的便捷工厂方法。
    /// </summary>
    public static LlmInvocationResult Success(int responseTimeMs, string? successMessage, int? successType = null)
    {
        return new LlmInvocationResult
        {
            IsSuccessful = true,
            SuccessMessage = successMessage,
            ResponseTimeMs = responseTimeMs,
            SuccessType = successType ?? 0
        };
    }

    /// <summary>
    ///     生成失败结果的便捷工厂方法。
    /// </summary>
    public static LlmInvocationResult Failure(string errorMessage)
    {
        return new LlmInvocationResult
        {
            IsSuccessful = false,
            ErrorMessage = errorMessage,
            ResponseTimeMs = -1
        };
    }
}