namespace LLMAssessment.Core.Models.Enums;

/// <summary>
///     会话状态枚举
/// </summary>
public enum SessionState
{
    /// <summary>
    ///     尚未开始
    /// </summary>
    NotStarted,

    /// <summary>
    ///     正在进行中
    /// </summary>
    InProgress,

    /// <summary>
    ///     已完成
    /// </summary>
    Completed,

    /// <summary>
    ///     因错误而中止
    /// </summary>
    Faulted,

    /// <summary>
    ///     已挂起
    /// </summary>
    Suspended
}