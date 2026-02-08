namespace LLMAssessment.Core.Models.Configuration;

/// <summary>
///     会话状态持久化存储的配置项。
/// </summary>
public sealed class AssessmentSessionStateStoreOptions
{
    /// <summary>
    ///     快照根目录（相对路径会基于当前运行目录解析）。
    /// </summary>
    public string RootDirectory { get; set; } = "state-store";

    /// <summary>
    ///     是否输出带缩进的 JSON（便于审计查看）。
    /// </summary>
    public bool WriteIndented { get; set; }
}