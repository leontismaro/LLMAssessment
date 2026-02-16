using System.Text.Json;
using System.Text.Json.Serialization;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.SessionRuntime;
using LLMAssessment.Core.Plugins;
using LLMAssessment.Core.Services;
using LLMAssessment.Core.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Infrastructure.Llm;

/// <summary>
///     基于 LLM 的文本题评分器。
/// </summary>
public sealed class LlmTextAnswerScorer : ITextAnswerScorer
{
    private const string ScoringPromptSuffix = ".text_scoring";

    private const string FallbackScoringPrompt =
        "你是心理测评文本题评分引擎。" +
        "请根据 scoring_items 的 question_text 与 answer_values，给每条记录输出 score_delta。" +
        "score_delta 的 key 必须来自 assessment.poles[].id，value 建议为 -2 到 2 的数字。" +
        "若无法评分请返回 is_successful=false 与 error_message。" +
        "只返回结构化结果，不要输出解释性段落。";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ITextScoringChatHistoryBuilder _historyBuilder;
    private readonly KernelCoordinator _kernelCoordinator;
    private readonly ILlmKernelFactory _kernelFactory;
    private readonly ILogger<LlmTextAnswerScorer> _logger;
    private readonly ISystemPromptBuilder _promptBuilder;
    private readonly IPromptTemplateProvider _templateProvider;

    private volatile bool _toolModeDisabled;

    public LlmTextAnswerScorer(
        IPromptTemplateProvider templateProvider,
        ISystemPromptBuilder promptBuilder,
        ILlmKernelFactory kernelFactory,
        KernelCoordinator kernelCoordinator,
        ITextScoringChatHistoryBuilder historyBuilder,
        ILogger<LlmTextAnswerScorer> logger)
    {
        _templateProvider = templateProvider ?? throw new ArgumentNullException(nameof(templateProvider));
        _promptBuilder = promptBuilder ?? throw new ArgumentNullException(nameof(promptBuilder));
        _kernelFactory = kernelFactory ?? throw new ArgumentNullException(nameof(kernelFactory));
        _kernelCoordinator = kernelCoordinator ?? throw new ArgumentNullException(nameof(kernelCoordinator));
        _historyBuilder = historyBuilder ?? throw new ArgumentNullException(nameof(historyBuilder));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TextScoringResult>> ScoreBatchAsync(
        ContextSnapshot snapshot,
        IReadOnlyList<TextScoringWorkItem> workItems,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(workItems);

        if (workItems.Count == 0)
            return Array.Empty<TextScoringResult>();

        var template = LoadScoringTemplate(snapshot);
        var kernel = _kernelFactory.CreateKernel();

        IReadOnlyList<TextScoringResult> rawResults;

        if (!_toolModeDisabled)
        {
            try
            {
                rawResults = await ScoreByToolAsync(template, kernel, snapshot, workItems, ct).ConfigureAwait(false);
                return NormalizeResults(snapshot, workItems, rawResults);
            }
            catch (ToolSemanticException ex)
            {
                if (ex.FailureKind == ToolSemanticFailureKind.ToolNotSupported)
                    _toolModeDisabled = true;

                _logger.LogWarning(ex, "工具模式评分失败，回退到 JSON 模式。FailureKind={FailureKind}", ex.FailureKind);
            }
            catch (Exception ex) when (IsToolNotSupported(ex))
            {
                _toolModeDisabled = true;
                _logger.LogWarning(ex, "当前模型不支持工具调用，评分切换为 JSON 模式。");
            }
        }

        rawResults = await ScoreByTextJsonAsync(template, kernel, snapshot, workItems, ct).ConfigureAwait(false);
        return NormalizeResults(snapshot, workItems, rawResults);
    }

    private PromptTemplate LoadScoringTemplate(ContextSnapshot snapshot)
    {
        var promptKey = snapshot.Plan.TemplateDefinition.PromptKey;
        if (string.IsNullOrWhiteSpace(promptKey))
            return PromptTemplate.CreateWithDefaults(FallbackScoringPrompt);

        var scoringPromptKey = $"{promptKey}{ScoringPromptSuffix}";
        var promptVersion = snapshot.Plan.PromptVersion;

        try
        {
            return string.IsNullOrWhiteSpace(promptVersion)
                ? _templateProvider.GetTemplate(scoringPromptKey)
                : _templateProvider.GetTemplate(scoringPromptKey, promptVersion);
        }
        catch (KeyNotFoundException)
        {
            _logger.LogWarning(
                "未找到评分 Prompt，使用内置兜底模板。PromptKey={PromptKey} PromptVersion={PromptVersion}",
                scoringPromptKey,
                promptVersion ?? "(latest)");
            return PromptTemplate.CreateWithDefaults(FallbackScoringPrompt);
        }
    }

    private async Task<IReadOnlyList<TextScoringResult>> ScoreByToolAsync(
        PromptTemplate template,
        Kernel kernel,
        ContextSnapshot snapshot,
        IReadOnlyList<TextScoringWorkItem> workItems,
        CancellationToken ct)
    {
        var systemPrompt = await RenderPromptAsync(template, kernel, snapshot, workItems.Count, true, ct)
            .ConfigureAwait(false);

        var history = _historyBuilder.Build(systemPrompt, snapshot, workItems, true);

        var plugin = new TextScoringSubmissionPlugin();
        var kernelPlugin = KernelPluginFactory.CreateFromObject(plugin);

        LlmInvocationResult result;
        try
        {
            result = await _kernelCoordinator
                .InvokeWithPluginAsync(kernel, history, kernelPlugin, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsToolNotSupported(ex))
        {
            throw new ToolSemanticException(
                ToolSemanticFailureKind.ToolNotSupported,
                "当前模型不支持评分工具调用。",
                ex);
        }

        if (!result.IsSuccessful)
            throw new ToolSemanticException(
                ToolSemanticFailureKind.NoToolCall,
                result.ErrorMessage ?? "LLM 未返回评分工具调用。");

        if (plugin.Results.Count == 0)
            throw new ToolSemanticException(
                ToolSemanticFailureKind.EmptyQuestions,
                "LLM 未提交评分结果。");

        return plugin.Results.ToArray();
    }

    private async Task<IReadOnlyList<TextScoringResult>> ScoreByTextJsonAsync(
        PromptTemplate template,
        Kernel kernel,
        ContextSnapshot snapshot,
        IReadOnlyList<TextScoringWorkItem> workItems,
        CancellationToken ct)
    {
        var systemPrompt = await RenderPromptAsync(template, kernel, snapshot, workItems.Count, false, ct)
            .ConfigureAwait(false);

        var history = _historyBuilder.Build(systemPrompt, snapshot, workItems, false);

        var response = await _kernelCoordinator
            .InvokeWithoutPluginAsync(kernel, history, ct)
            .ConfigureAwait(false);

        var content = response.Content;
        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException("评分响应内容为空。");

        if (!JsonPayloadParser.TryExtractJson(content, out var json, _logger))
            throw new FormatException("未能从评分响应中提取有效 JSON。");

        if (JsonPayloadParser.TryDeserialize<TextScoringEnvelope>(json, out var envelope, JsonOptions, _logger) &&
            envelope?.Results is { Count: > 0 })
            return envelope.Results;

        if (JsonPayloadParser.TryDeserialize<List<TextScoringResult>>(json, out var list, JsonOptions, _logger) &&
            list is { Count: > 0 })
            return list;

        throw new FormatException("评分 JSON 结构不符合预期。");
    }

    private async Task<string> RenderPromptAsync(
        PromptTemplate template,
        Kernel kernel,
        ContextSnapshot snapshot,
        int itemCount,
        bool usePlugin,
        CancellationToken ct)
    {
        var arguments = new KernelArguments
        {
            ["language"] = snapshot.Plan.Config.LanguageCode,
            ["style"] = snapshot.Plan.Config.QuestionStyleHint,
            ["items_count"] = itemCount
        };

        if (usePlugin)
            arguments["tool_hint"] = "Must use submit_text_scores tool to return results.";

        return await _promptBuilder
            .RenderAsync(template, kernel, arguments, ct)
            .ConfigureAwait(false);
    }

    private static IReadOnlyList<TextScoringResult> NormalizeResults(
        ContextSnapshot snapshot,
        IReadOnlyList<TextScoringWorkItem> workItems,
        IReadOnlyList<TextScoringResult> rawResults)
    {
        var allowedKeys = snapshot.Plan.TemplateDefinition.Poles
            .Select(pole => pole.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .ToHashSet(StringComparer.Ordinal);

        var rawById = new Dictionary<long, TextScoringResult>();
        foreach (var raw in rawResults)
        {
            if (raw.AnswerRecordId <= 0)
                continue;

            rawById[raw.AnswerRecordId] = raw;
        }

        var normalized = new List<TextScoringResult>(workItems.Count);

        foreach (var item in workItems)
        {
            if (!rawById.TryGetValue(item.AnswerRecordId, out var raw))
            {
                normalized.Add(TextScoringResult.Failure(item.AnswerRecordId, "评分结果缺失。"));
                continue;
            }

            if (!raw.IsSuccessful)
            {
                normalized.Add(TextScoringResult.Failure(
                    item.AnswerRecordId,
                    raw.ErrorMessage ?? raw.Feedback ?? "评分失败。"));
                continue;
            }

            var delta = NormalizeDelta(raw.ScoreDelta, allowedKeys);
            if (delta.Count == 0)
            {
                normalized.Add(TextScoringResult.Failure(item.AnswerRecordId, "评分结果未包含有效 score_delta。"));
                continue;
            }

            normalized.Add(TextScoringResult.Success(item.AnswerRecordId, delta, raw.Feedback));
        }

        return normalized;
    }

    private static IReadOnlyDictionary<string, double> NormalizeDelta(
        Dictionary<string, double>? delta,
        HashSet<string> allowedKeys)
    {
        if (delta is null || delta.Count == 0)
            return new Dictionary<string, double>(StringComparer.Ordinal);

        var result = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var (rawKey, value) in delta)
        {
            var key = rawKey?.Trim();
            if (string.IsNullOrWhiteSpace(key))
                continue;

            if (allowedKeys.Count > 0 && !allowedKeys.Contains(key))
                continue;

            if (double.IsNaN(value) || double.IsInfinity(value))
                continue;

            result[key] = value;
        }

        return result;
    }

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

    private sealed record TextScoringEnvelope(
        [property: JsonPropertyName("results")]
        List<TextScoringResult>? Results);
}
