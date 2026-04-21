using LLMAssessment.Core.Models.SessionPersistence;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     结果分析对话历史构建器。
/// </summary>
public interface IResultAnalysisChatHistoryBuilder
{
    /// <summary>
    ///     基于会话快照构建结果分析 ChatHistory。
    /// </summary>
    ChatHistory Build(
        string systemPrompt,
        SessionSnapshot snapshot,
        bool usePlugin);
}
