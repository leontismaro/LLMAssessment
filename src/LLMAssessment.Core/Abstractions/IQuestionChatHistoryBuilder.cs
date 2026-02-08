using LLMAssessment.Core.Models.SessionRuntime;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     出题对话历史构建器：负责将快照与协议约束注入到 ChatHistory 中。
/// </summary>
public interface IQuestionChatHistoryBuilder
{
    /// <summary>
    ///     构建用于生成题目的 ChatHistory（包含 Guard、系统 Prompt 与上下文快照注入）。
    /// </summary>
    /// <param name="systemPrompt">已渲染的系统 Prompt</param>
    /// <param name="snapshot">会话快照</param>
    /// <param name="batchSize">本批次题量</param>
    /// <param name="usePlugin">是否启用工具模式</param>
    ChatHistory Build(
        string systemPrompt,
        ContextSnapshot snapshot,
        int batchSize,
        bool usePlugin);
}