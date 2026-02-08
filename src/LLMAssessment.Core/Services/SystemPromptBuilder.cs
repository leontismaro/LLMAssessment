using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;

namespace LLMAssessment.Core.Services;

/// <summary>
///     基于 SK 模板引擎的系统 Prompt 渲染器。
/// </summary>
public sealed class SystemPromptBuilder : ISystemPromptBuilder
{
    private readonly KernelPromptTemplateFactory _templateFactory;

    public SystemPromptBuilder()
        : this(new KernelPromptTemplateFactory(NullLoggerFactory.Instance))
    {
    }

    internal SystemPromptBuilder(KernelPromptTemplateFactory templateFactory)
    {
        _templateFactory = templateFactory ?? throw new ArgumentNullException(nameof(templateFactory));
    }

    public async Task<string> RenderAsync(
        PromptTemplate template,
        Kernel kernel,
        KernelArguments arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(arguments);

        var config = new PromptTemplateConfig(template.Content)
        {
            TemplateFormat = PromptTemplateConfig.SemanticKernelTemplateFormat
        };

        if (!_templateFactory.TryCreate(config, out var promptTemplate) || promptTemplate is null)
            throw new InvalidOperationException("无法创建 Prompt 模板实例。");

        return await promptTemplate.RenderAsync(kernel, arguments, cancellationToken).ConfigureAwait(false);
    }
}