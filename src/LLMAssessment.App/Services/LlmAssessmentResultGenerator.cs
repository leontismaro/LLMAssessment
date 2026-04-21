using System.Text.Json;
using System.Text.Json.Serialization;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.SessionPersistence;
using LLMAssessment.Core.Models.SessionResults;
using LLMAssessment.Core.Plugins;
using LLMAssessment.Core.Services;
using LLMAssessment.Core.Utilities;
using LLMAssessment.Infrastructure.Llm;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;

namespace LLMAssessment.App.Services;

/// <summary>
///     基于 LLM 的结果生成器：工具优先，失败降级文本 JSON。
/// </summary>
public sealed class LlmAssessmentResultGenerator
{
    private const string ResultPromptSuffix = ".result_analysis";
    private const int ResultSchemaVersion = 2;
    private const string ResultSource = "llm_structured";
    private const string RawFallbackSource = "llm_raw_fallback";
    private const string FallbackResultPrompt =
        "你是心理测评结果分析引擎。请基于 result_context 生成结构化结果。" +
        "输出对象必须包含 title、summary、sections、raw_text。" +
        "sections 的每项包含 key/title/type，可选 text/items/pairs/scores。" +
        "type 只允许 markdown、bullet_list、key_value、score_list。" +
        "当要求调用工具时必须调用 submit_result；当要求文本输出时仅输出 JSON。";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private readonly IResultAnalysisChatHistoryBuilder _historyBuilder;
    private readonly KernelCoordinator _kernelCoordinator;
    private readonly ILlmKernelFactory _kernelFactory;
    private readonly ILogger<LlmAssessmentResultGenerator> _logger;
    private readonly ISystemPromptBuilder _promptBuilder;
    private readonly IPromptTemplateProvider _templateProvider;
    private volatile bool _toolModeDisabled;

    public LlmAssessmentResultGenerator(
        IPromptTemplateProvider templateProvider,
        ISystemPromptBuilder promptBuilder,
        ILlmKernelFactory kernelFactory,
        KernelCoordinator kernelCoordinator,
        IResultAnalysisChatHistoryBuilder historyBuilder,
        ILogger<LlmAssessmentResultGenerator> logger)
    {
        _templateProvider = templateProvider ?? throw new ArgumentNullException(nameof(templateProvider));
        _promptBuilder = promptBuilder ?? throw new ArgumentNullException(nameof(promptBuilder));
        _kernelFactory = kernelFactory ?? throw new ArgumentNullException(nameof(kernelFactory));
        _kernelCoordinator = kernelCoordinator ?? throw new ArgumentNullException(nameof(kernelCoordinator));
        _historyBuilder = historyBuilder ?? throw new ArgumentNullException(nameof(historyBuilder));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    ///     生成结构化会话结果。
    /// </summary>
    public async Task<SessionAssessmentResult> GenerateAsync(
        SessionSnapshot snapshot,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var template = LoadResultTemplate(snapshot);
        var kernel = _kernelFactory.CreateKernel();

        if (!_toolModeDisabled)
        {
            try
            {
                var toolPayload = await GenerateByToolAsync(template, kernel, snapshot, ct).ConfigureAwait(false);
                return BuildStructuredResult(snapshot, toolPayload, ResultSource, null, null);
            }
            catch (ToolSemanticException ex)
            {
                if (ex.FailureKind == ToolSemanticFailureKind.ToolNotSupported)
                    _toolModeDisabled = true;

                _logger.LogWarning(
                    ex,
                    "结果工具模式失败，回退文本模式。FailureKind={FailureKind} SessionId={SessionId}",
                    ex.FailureKind,
                    snapshot.SessionId);
            }
            catch (Exception ex) when (IsToolNotSupported(ex))
            {
                _toolModeDisabled = true;
                _logger.LogWarning(ex, "当前模型不支持结果工具调用，回退文本模式。SessionId={SessionId}", snapshot.SessionId);
            }
        }

        var rawContent = await GenerateTextContentAsync(template, kernel, snapshot, ct).ConfigureAwait(false);
        if (TryParsePayload(rawContent, out var payload, out var parseError))
            return BuildStructuredResult(snapshot, payload, ResultSource, rawContent, null);

        _logger.LogWarning(
            "结果 JSON 解析失败，使用 RawText 回退。SessionId={SessionId} Error={Error}",
            snapshot.SessionId,
            parseError);
        return BuildRawFallbackResult(snapshot, rawContent, parseError);
    }

    private PromptTemplate LoadResultTemplate(SessionSnapshot snapshot)
    {
        var promptKey = snapshot.Plan.TemplateDefinition.PromptKey;
        if (string.IsNullOrWhiteSpace(promptKey))
            return PromptTemplate.CreateWithDefaults(FallbackResultPrompt);

        var resultPromptKey = $"{promptKey}{ResultPromptSuffix}";
        var promptVersion = snapshot.Plan.PromptVersion;

        try
        {
            return string.IsNullOrWhiteSpace(promptVersion)
                ? _templateProvider.GetTemplate(resultPromptKey)
                : _templateProvider.GetTemplate(resultPromptKey, promptVersion);
        }
        catch (KeyNotFoundException)
        {
            _logger.LogWarning(
                "未找到结果分析 Prompt，使用内置兜底模板。PromptKey={PromptKey} PromptVersion={PromptVersion}",
                resultPromptKey,
                promptVersion ?? "(latest)");
            return PromptTemplate.CreateWithDefaults(FallbackResultPrompt);
        }
    }

    private async Task<ResultAnalysisPayload> GenerateByToolAsync(
        PromptTemplate template,
        Kernel kernel,
        SessionSnapshot snapshot,
        CancellationToken ct)
    {
        var systemPrompt = await RenderPromptAsync(template, kernel, snapshot, true, ct).ConfigureAwait(false);
        var history = _historyBuilder.Build(systemPrompt, snapshot, true);
        var plugin = new ResultAnalysisSubmissionPlugin();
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
                "当前模型不支持结果工具调用。",
                ex);
        }

        if (!result.IsSuccessful)
            throw new ToolSemanticException(
                ToolSemanticFailureKind.NoToolCall,
                result.ErrorMessage ?? "LLM 未返回结果工具调用。");

        if (plugin.Result is null)
            throw new ToolSemanticException(
                ToolSemanticFailureKind.EmptyQuestions,
                "LLM 未提交结构化结果。");

        return plugin.Result;
    }

    private async Task<string> GenerateTextContentAsync(
        PromptTemplate template,
        Kernel kernel,
        SessionSnapshot snapshot,
        CancellationToken ct)
    {
        var systemPrompt = await RenderPromptAsync(template, kernel, snapshot, false, ct).ConfigureAwait(false);
        var history = _historyBuilder.Build(systemPrompt, snapshot, false);
        var response = await _kernelCoordinator
            .InvokeWithoutPluginAsync(kernel, history, ct)
            .ConfigureAwait(false);

        var content = response.Content;
        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException("结果分析响应内容为空。");

        return content;
    }

    private async Task<string> RenderPromptAsync(
        PromptTemplate template,
        Kernel kernel,
        SessionSnapshot snapshot,
        bool usePlugin,
        CancellationToken ct)
    {
        var targetQuestionCount = Math.Max(snapshot.Plan.Config.QuestionCount, 0);
        var answeredCount = snapshot.Answers.Count;
        var completionRate = targetQuestionCount <= 0
            ? 0
            : Math.Min(1d, answeredCount / (double)targetQuestionCount);

        var arguments = new KernelArguments
        {
            ["language"] = snapshot.Plan.Config.LanguageCode,
            ["style"] = snapshot.Plan.Config.QuestionStyleHint,
            ["answered_count"] = answeredCount,
            ["target_question_count"] = targetQuestionCount,
            ["completion_rate"] = completionRate
        };

        if (usePlugin)
            arguments["tool_hint"] = "Must call submit_result to return structured output.";

        return await _promptBuilder
            .RenderAsync(template, kernel, arguments, ct)
            .ConfigureAwait(false);
    }

    private bool TryParsePayload(string content, out ResultAnalysisPayload payload, out string error)
    {
        payload = new ResultAnalysisPayload();
        error = string.Empty;

        if (!JsonPayloadParser.TryExtractJson(content, out var json, _logger))
        {
            error = "未能从响应中提取 JSON。";
            return false;
        }

        if (JsonPayloadParser.TryDeserialize<ResultAnalysisPayload>(json, out var parsed, JsonOptions, _logger) &&
            parsed is not null &&
            HasUsefulContent(parsed))
        {
            payload = parsed;
            return true;
        }

        if (JsonPayloadParser.TryDeserialize<ResultAnalysisEnvelope>(json, out var envelope, JsonOptions, _logger) &&
            envelope?.Result is not null &&
            HasUsefulContent(envelope.Result))
        {
            payload = envelope.Result;
            return true;
        }

        error = "JSON 结构不符合预期 schema。";
        return false;
    }

    private static bool HasUsefulContent(ResultAnalysisPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (!string.IsNullOrWhiteSpace(payload.Title))
            return true;
        if (!string.IsNullOrWhiteSpace(payload.Summary))
            return true;
        if (!string.IsNullOrWhiteSpace(payload.RawText))
            return true;

        return payload.Sections is { Count: > 0 };
    }

    private static SessionAssessmentResult BuildStructuredResult(
        SessionSnapshot snapshot,
        ResultAnalysisPayload payload,
        string source,
        string? rawContentFallback,
        string? parseError)
    {
        var templateDefinition = snapshot.Plan.TemplateDefinition;
        var targetQuestionCount = Math.Max(snapshot.Plan.Config.QuestionCount, 0);
        var answeredCount = snapshot.Answers.Count;
        var completionRate = targetQuestionCount <= 0
            ? 0
            : Math.Min(1d, answeredCount / (double)targetQuestionCount);

        var title = Normalize(payload.Title) ?? $"{templateDefinition.Title} · 结果分析";
        var summary = Normalize(payload.Summary) ??
                      $"已基于 {answeredCount}/{targetQuestionCount} 题作答生成结果（完成率 {completionRate:P0}）。";
        var sections = NormalizeSections(payload.Sections);
        var rawText = Normalize(payload.RawText);

        if (string.IsNullOrWhiteSpace(rawText))
            rawText = BuildRawText(title, summary, sections);

        if (string.IsNullOrWhiteSpace(rawText) && !string.IsNullOrWhiteSpace(rawContentFallback))
            rawText = rawContentFallback.Trim();

        if (string.IsNullOrWhiteSpace(rawText))
            rawText = parseError ?? "结果为空。";

        return new SessionAssessmentResult(
            ResultSchemaVersion,
            snapshot.SessionId,
            templateDefinition.Id,
            source,
            title,
            summary,
            sections,
            rawText,
            DateTimeOffset.UtcNow);
    }

    private static SessionAssessmentResult BuildRawFallbackResult(
        SessionSnapshot snapshot,
        string rawText,
        string parseError)
    {
        var templateDefinition = snapshot.Plan.TemplateDefinition;
        var title = $"{templateDefinition.Title} · 原始结果";
        var summary = $"结构化解析失败，已回退原文展示：{parseError}";
        var resolvedRaw = string.IsNullOrWhiteSpace(rawText)
            ? parseError
            : rawText.Trim();

        return new SessionAssessmentResult(
            ResultSchemaVersion,
            snapshot.SessionId,
            templateDefinition.Id,
            RawFallbackSource,
            title,
            summary,
            Array.Empty<ResultSection>(),
            resolvedRaw,
            DateTimeOffset.UtcNow);
    }

    private static IReadOnlyList<ResultSection> NormalizeSections(IReadOnlyList<ResultSectionPayload>? sections)
    {
        if (sections is null || sections.Count == 0)
            return Array.Empty<ResultSection>();

        var normalized = new List<ResultSection>(sections.Count);
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            var text = Normalize(section.Text);
            var items = section.Items?
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item.Trim())
                .ToArray();
            var pairs = section.Pairs?
                .Where(item => !string.IsNullOrWhiteSpace(item.Key) && !string.IsNullOrWhiteSpace(item.Value))
                .Select(item => new ResultKeyValueItem(item.Key!.Trim(), item.Value!.Trim()))
                .ToArray();
            var scores = section.Scores?
                .Where(item => !string.IsNullOrWhiteSpace(item.Label) && !double.IsNaN(item.Value) &&
                               !double.IsInfinity(item.Value))
                .Select(item => new ResultScoreItem(item.Label!.Trim(), item.Value))
                .ToArray();

            var hasText = !string.IsNullOrWhiteSpace(text);
            var hasItems = items is { Length: > 0 };
            var hasPairs = pairs is { Length: > 0 };
            var hasScores = scores is { Length: > 0 };
            if (!hasText && !hasItems && !hasPairs && !hasScores)
                continue;

            var type = ResolveSectionType(section.Type, hasText, hasItems, hasPairs, hasScores);
            var key = Normalize(section.Key) ?? $"section_{i + 1}";
            var title = Normalize(section.Title) ?? key;

            normalized.Add(new ResultSection(
                key,
                title,
                type,
                text,
                hasItems ? items : null,
                hasPairs ? pairs : null,
                hasScores ? scores : null));
        }

        return normalized;
    }

    private static string ResolveSectionType(
        string? type,
        bool hasText,
        bool hasItems,
        bool hasPairs,
        bool hasScores)
    {
        var normalized = Normalize(type)?.ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            if (normalized == ResultSectionTypes.Markdown && hasText)
                return normalized;
            if (normalized == ResultSectionTypes.BulletList && hasItems)
                return normalized;
            if (normalized == ResultSectionTypes.KeyValue && hasPairs)
                return normalized;
            if (normalized == ResultSectionTypes.ScoreList && hasScores)
                return normalized;
        }

        if (hasItems)
            return ResultSectionTypes.BulletList;
        if (hasPairs)
            return ResultSectionTypes.KeyValue;
        if (hasScores)
            return ResultSectionTypes.ScoreList;
        return ResultSectionTypes.Markdown;
    }

    private static string BuildRawText(
        string title,
        string summary,
        IReadOnlyList<ResultSection> sections)
    {
        var lines = new List<string> { title, summary };

        foreach (var section in sections)
        {
            if (!string.IsNullOrWhiteSpace(section.Title))
                lines.Add($"[{section.Title}]");

            if (section.Text is not null && !string.IsNullOrWhiteSpace(section.Text))
                lines.Add(section.Text);

            if (section.Items is { Count: > 0 })
                lines.AddRange(section.Items.Select(item => $"- {item}"));

            if (section.Pairs is { Count: > 0 })
                lines.AddRange(section.Pairs.Select(item => $"{item.Key}: {item.Value}"));

            if (section.Scores is { Count: > 0 })
                lines.AddRange(section.Scores.Select(item => $"{item.Label}: {item.Value:F2}"));
        }

        return string.Join(Environment.NewLine, lines.Where(line => !string.IsNullOrWhiteSpace(line)));
    }

    private static string? Normalize(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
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

    private sealed record ResultAnalysisEnvelope(ResultAnalysisPayload? Result);
}
