namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     系统 Guard Prompt 提供器。
///     <para>
///         Guard 的设计目标：系统强制 prepend，用户模板不可覆盖，用于稳定协议与输出约束。
///     </para>
/// </summary>
public interface IGuardPromptProvider
{
    /// <summary>
    ///     获取 Tool 模式 Guard（要求模型必须调用工具提交结构化题目）。
    /// </summary>
    string GetToolGuard();

    /// <summary>
    ///     获取 JSON 模式 Guard（要求模型输出严格 JSON，供未来 fallback 使用）。
    /// </summary>
    string GetJsonGuard();
}