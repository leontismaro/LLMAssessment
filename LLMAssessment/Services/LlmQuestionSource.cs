using System.Text.Json;
using System.Text.Json.Serialization;
using LLMAssessment.Abstractions;
using LLMAssessment.Models;
using LLMAssessment.Models.Configuration;
using LLMAssessment.Models.Dto;
using LLMAssessment.Models.SessionRuntime;
using LLMAssessment.Plugins;
using LLMAssessment.Utilities;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Services;

public sealed class LlmQuestionSource : IQuestionSource
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IGuardPromptProvider? _guardPromptProvider;
    private readonly KernelCoordinator _kernelCoordinator;

    private readonly ILlmKernelFactory _kernelFactory;
    private readonly ISystemPromptBuilder _promptBuilder;
    private readonly PromptTemplateOptions _templateOptions;
    private readonly PromptTemplateParser _templateParser;

    public LlmQuestionSource(
        PromptTemplateParser parser,
        ISystemPromptBuilder promptBuilder,
        ILlmKernelFactory kernelFactory,
        KernelCoordinator kernelCoordinator,
        IOptions<PromptTemplateOptions> templateOptions,
        IGuardPromptProvider? guardPromptProvider = null)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(promptBuilder);
        ArgumentNullException.ThrowIfNull(kernelFactory);
        ArgumentNullException.ThrowIfNull(kernelCoordinator);
        ArgumentNullException.ThrowIfNull(templateOptions);

        _templateParser = parser;
        _promptBuilder = promptBuilder;
        _kernelFactory = kernelFactory;
        _kernelCoordinator = kernelCoordinator;
        _templateOptions = templateOptions.Value;
        _guardPromptProvider = guardPromptProvider;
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

        // 2) 组装渲染参数
        var arguments = new KernelArguments
        {
            ["language"] = snapshot.Plan.Config.LanguageCode,
            ["style"] = snapshot.Plan.Config.QuestionStyleHint,
            ["batch_size"] = batchSize
        };

        if (usePlugin)
            arguments["tool_hint"] = "Must use the 'submit_questions' tool to return results.";

        // 3) 渲染 Prompt
        var kernel = _kernelFactory.CreateKernel();
        var systemPrompt = await _promptBuilder.RenderAsync(
                template,
                kernel,
                arguments,
                cancellationToken)
            .ConfigureAwait(false);

        var history = BuildHistory(systemPrompt, usePlugin);

        return usePlugin
            ? await FetchByToolAsync(kernel, history, cancellationToken).ConfigureAwait(false)
            : await FetchByTextJsonAsync(kernel, history, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     根据快照定位并解析 Prompt 模板文件。
    /// </summary>
    private PromptTemplate LoadTemplate(ContextSnapshot snapshot)
    {
        var promptKey = snapshot.Plan.TemplateId.PromptKey;
        if (string.IsNullOrWhiteSpace(promptKey))
            throw new InvalidOperationException("PromptKey 为空，无法定位模板文件。");

        var templatePath = ResolveTemplatePath(promptKey);
        if (!File.Exists(templatePath))
            throw new FileNotFoundException($"未找到 Prompt 模板文件: {templatePath}", templatePath);

        return _templateParser.ParseFile(templatePath);
    }

    /// <summary>
    ///     解析模板路径（支持绝对/相对路径）。
    /// </summary>
    private string ResolveTemplatePath(string promptKey)
    {
        if (Path.IsPathRooted(promptKey))
            return promptKey;

        var root = _templateOptions.TemplateDirectory;
        var baseDir = Path.IsPathRooted(root)
            ? root
            : Path.Combine(AppContext.BaseDirectory, root);

        return Path.Combine(baseDir, promptKey);
    }

    /// <summary>
    ///     组装系统对话历史（含 Guard 与系统 Prompt）。
    /// </summary>
    private ChatHistory BuildHistory(string systemPrompt, bool usePlugin)
    {
        var history = new ChatHistory();
        var guard = GetGuardPrompt(usePlugin);
        if (!string.IsNullOrWhiteSpace(guard))
            history.AddSystemMessage(guard);

        history.AddSystemMessage(systemPrompt);
        return history;
    }

    /// <summary>
    ///     根据模式选择 Guard 提示。
    /// </summary>
    private string? GetGuardPrompt(bool usePlugin)
    {
        if (_guardPromptProvider is null)
            return null;

        return usePlugin
            ? _guardPromptProvider.GetToolGuard()
            : _guardPromptProvider.GetJsonGuard();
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
        var result = await _kernelCoordinator.InvokeWithPluginAsync(
                kernel,
                history,
                kernelPlugin,
                cancellationToken)
            .ConfigureAwait(false);

        if (!result.IsSuccessful)
            throw new InvalidOperationException(result.ErrorMessage ?? "LLM 未提交题目。");

        if (plugin.Questions.Count == 0)
            throw new InvalidOperationException("LLM 未返回题目列表。");

        return plugin.Questions.ToList();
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
