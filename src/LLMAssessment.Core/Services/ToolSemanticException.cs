namespace LLMAssessment.Core.Services;

/// <summary>
///     工具模式语义失败异常（可降级为文本模式）。
/// </summary>
public sealed class ToolSemanticException : Exception
{
    public ToolSemanticException(
        ToolSemanticFailureKind failureKind,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        FailureKind = failureKind;
    }

    /// <summary>
    ///     语义失败类型。
    /// </summary>
    public ToolSemanticFailureKind FailureKind { get; }
}

/// <summary>
///     工具模式语义失败类型。
/// </summary>
public enum ToolSemanticFailureKind
{
    NoToolCall = 1,
    EmptyQuestions = 2,
    ToolNotSupported = 3
}