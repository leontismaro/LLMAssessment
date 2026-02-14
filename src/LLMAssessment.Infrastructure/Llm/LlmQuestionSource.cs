using System.Text.Json;
using System.Text.Json.Serialization;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.SessionRuntime;
using LLMAssessment.Core.Plugins;
using LLMAssessment.Core.Services;
using LLMAssessment.Core.Utilities;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Infrastructure.Llm;

public sealed class LlmQuestionSource : IQuestionSource
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IQuestionChatHistoryBuilder _historyBuilder;
    private readonly KernelCoordinator _kernelCoordinator;

    private readonly ILlmKernelFactory _kernelFactory;
    private readonly ISystemPromptBuilder _promptBuilder;
    private readonly IPromptTemplateProvider _templateProvider;
    private volatile bool _toolModeDisabled;

    public LlmQuestionSource(
        IPromptTemplateProvider templateProvider,
        ISystemPromptBuilder promptBuilder,
        ILlmKernelFactory kernelFactory,
        KernelCoordinator kernelCoordinator,
        IGuardPromptProvider? guardPromptProvider = null,
        IQuestionChatHistoryBuilder? historyBuilder = null)
    {
        ArgumentNullException.ThrowIfNull(templateProvider);
        ArgumentNullException.ThrowIfNull(promptBuilder);
        ArgumentNullException.ThrowIfNull(kernelFactory);
        ArgumentNullException.ThrowIfNull(kernelCoordinator);

        _templateProvider = templateProvider;
        _promptBuilder = promptBuilder;
        _kernelFactory = kernelFactory;
        _kernelCoordinator = kernelCoordinator;
        _historyBuilder = historyBuilder ?? new QuestionChatHistoryBuilder(guardPromptProvider);
    }

    /// <summary>
    ///     拉取一批题目（按配置决定工具模式或文本模式）。
    /// </summary>
    public async Task<List<Question>> FetchBatchAsync(
        int batchSize,
        ContextSnapshot snapshot,
        bool usePlugin,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentNullException.ThrowIfNull(snapshot);

        // 1) 加载模板
        var template = LoadTemplate(snapshot);

        var kernel = _kernelFactory.CreateKernel();

        if (!usePlugin || _toolModeDisabled)
            return await FetchByModeAsync(
                    template,
                    kernel,
                    snapshot,
                    batchSize,
                    false,
                    cancellationToken)
                .ConfigureAwait(false);

        try
        {
            return await FetchByModeAsync(
                    template,
                    kernel,
                    snapshot,
                    batchSize,
                    true,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ToolSemanticException ex)
        {
            if (ex.FailureKind == ToolSemanticFailureKind.ToolNotSupported)
                _toolModeDisabled = true;

            return await FetchByModeAsync(
                    template,
                    kernel,
                    snapshot,
                    batchSize,
                    false,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     根据快照定位并解析 Prompt 模板文件。
    /// </summary>
    private PromptTemplate LoadTemplate(ContextSnapshot snapshot)
    {
        var promptKey = snapshot.Plan.TemplateDefinition.PromptKey;
        if (string.IsNullOrWhiteSpace(promptKey))
            throw new InvalidOperationException("PromptKey 为空，无法定位模板文件。");

        return _templateProvider.GetTemplate(promptKey);
    }

    /// <summary>
    ///     根据模式渲染并拉取题目。
    /// </summary>
    private async Task<List<Question>> FetchByModeAsync(
        PromptTemplate template,
        Kernel kernel,
        ContextSnapshot snapshot,
        int batchSize,
        bool usePlugin,
        CancellationToken cancellationToken)
    {
        var systemPrompt = await RenderPromptAsync(
                template,
                kernel,
                snapshot,
                batchSize,
                usePlugin,
                cancellationToken)
            .ConfigureAwait(false);

        var history = _historyBuilder.Build(systemPrompt, snapshot, batchSize, usePlugin);

        return usePlugin
            ? await FetchByToolAsync(kernel, history, cancellationToken).ConfigureAwait(false)
            : await FetchByTextJsonAsync(kernel, history, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     渲染系统 Prompt（按模式决定是否包含工具提示）。
    /// </summary>
    private async Task<string> RenderPromptAsync(
        PromptTemplate template,
        Kernel kernel,
        ContextSnapshot snapshot,
        int batchSize,
        bool usePlugin,
        CancellationToken cancellationToken)
    {
        var arguments = new KernelArguments
        {
            ["language"] = snapshot.Plan.Config.LanguageCode,
            ["style"] = snapshot.Plan.Config.QuestionStyleHint,
            ["batch_size"] = batchSize
        };

        if (usePlugin)
            arguments["tool_hint"] = "Must use the 'submit_questions' tool to return results.";

        return await _promptBuilder.RenderAsync(
                template,
                kernel,
                arguments,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     工具模式：通过插件收集题目。
    /// </summary>
    private async Task<List<Question>> FetchByToolAsync(
        Kernel kernel,
        ChatHistory history,
        CancellationToken cancellationToken)
    {
        var plugin = new QuestionSubmissionPlugin();
        var kernelPlugin = KernelPluginFactory.CreateFromObject(plugin);

        LlmInvocationResult result;
        try
        {
            result = await _kernelCoordinator.InvokeWithPluginAsync(
                    kernel,
                    history,
                    kernelPlugin,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsToolNotSupported(ex))
        {
            throw new ToolSemanticException(
                ToolSemanticFailureKind.ToolNotSupported,
                "当前模型不支持工具调用，已切换为文本模式。",
                ex);
        }

        if (!result.IsSuccessful)
            throw new ToolSemanticException(
                ToolSemanticFailureKind.NoToolCall,
                result.ErrorMessage ?? "LLM 未提交题目。");

        if (plugin.Questions.Count == 0)
            throw new ToolSemanticException(
                ToolSemanticFailureKind.EmptyQuestions,
                "LLM 未返回题目列表。");

        return plugin.Questions.ToList();
    }

    /// <summary>
    ///     判断异常是否表明模型不支持工具调用。
    /// </summary>
    private static bool IsToolNotSupported(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var message = current.Message;
            if (string.IsNullOrWhiteSpace(message))
                continue;

            var normalized = message.ToLowerInvariant();
            if (!ContainsToolIndicator(normalized))
                continue;

            if (normalized.Contains("not supported") ||
                normalized.Contains("unsupported") ||
                normalized.Contains("does not support") ||
                normalized.Contains("not enabled"))
                return true;
        }

        return false;
    }

    private static bool ContainsToolIndicator(string normalizedMessage)
    {
        return normalizedMessage.Contains("tool") ||
               normalizedMessage.Contains("function") ||
               normalizedMessage.Contains("tool_call") ||
               normalizedMessage.Contains("function_call");
    }

    /// <summary>
    ///     文本模式：解析 JSON 返回题目。
    /// </summary>
    private async Task<List<Question>> FetchByTextJsonAsync(
        Kernel kernel,
        ChatHistory history,
        CancellationToken cancellationToken)
    {
        var response = await _kernelCoordinator.InvokeWithoutPluginAsync(
                kernel,
                history,
                cancellationToken)
            .ConfigureAwait(false);

        var content = response.Content;
        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException("LLM 返回内容为空。");

        if (!JsonPayloadParser.TryExtractJson(content, out var json))
            throw new FormatException("未能从响应内容中提取有效的 JSON。");

        return ParseQuestionsFromJson(json);
    }

    /// <summary>
    ///     从 JSON 中解析题目列表（支持对象/数组两种结构）。
    /// </summary>
    private static List<Question> ParseQuestionsFromJson(string json)
    {
        if (JsonPayloadParser.TryDeserialize<QuestionPayloadEnvelope>(
                json,
                out var envelope,
                JsonOptions) &&
            envelope?.Questions?.Count > 0)
            return envelope.Questions.Select(payload => payload.ToQuestion()).ToList();

        if (JsonPayloadParser.TryDeserialize<List<QuestionPayload>>(
                json,
                out var payloads,
                JsonOptions) &&
            payloads is { Count: > 0 })
            return payloads.Select(payload => payload.ToQuestion()).ToList();

        throw new FormatException("题目 JSON 结构不符合预期。");
    }

    private sealed record QuestionPayloadEnvelope(
        [property: JsonPropertyName("questions")]
        List<QuestionPayload>? Questions);
}
