using LLMAssessment.Core.Models;
using Microsoft.SemanticKernel;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     系统 Prompt 渲染器。
/// </summary>
public interface ISystemPromptBuilder
{
    /// <summary>
    ///     渲染模板为最终 Prompt 文本。
    /// </summary>
    /// <param name="template">Prompt 模板</param>
    /// <param name="kernel">渲染内核</param>
    /// <param name="arguments">渲染参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task<string> RenderAsync(
        PromptTemplate template,
        Kernel kernel,
        KernelArguments arguments,
        CancellationToken cancellationToken);
}