using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.SessionRuntime;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     文本题评分对话历史构建器。
/// </summary>
public interface ITextScoringChatHistoryBuilder
{
    /// <summary>
    ///     基于会话快照与待评分项构建 ChatHistory。
    /// </summary>
    ChatHistory Build(
        string systemPrompt,
        ContextSnapshot snapshot,
        IReadOnlyList<TextScoringWorkItem> workItems,
        bool usePlugin);
}
