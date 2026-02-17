using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.SessionRuntime;
using LLMAssessment.Infrastructure.Llm;
using LLMAssessment.Infrastructure.Mock;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Infrastructure.Runtime;

/// <summary>
///     运行时文本评分路由器：根据配置在真实 LLM 与 MVP 评分器之间切换。
/// </summary>
public sealed class RuntimeTextAnswerScorer : ITextAnswerScorer
{
    private readonly LlmTextAnswerScorer _llmTextAnswerScorer;
    private readonly ILogger<RuntimeTextAnswerScorer> _logger;
    private readonly MvpTextAnswerScorer _mvpTextAnswerScorer;
    private readonly SystemLlmOptions _options;
    private int _lastMode = -1;

    public RuntimeTextAnswerScorer(
        LlmTextAnswerScorer llmTextAnswerScorer,
        MvpTextAnswerScorer mvpTextAnswerScorer,
        IOptions<SystemLlmOptions> options,
        ILogger<RuntimeTextAnswerScorer> logger)
    {
        _llmTextAnswerScorer = llmTextAnswerScorer ?? throw new ArgumentNullException(nameof(llmTextAnswerScorer));
        _mvpTextAnswerScorer = mvpTextAnswerScorer ?? throw new ArgumentNullException(nameof(mvpTextAnswerScorer));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TextScoringResult>> ScoreBatchAsync(
        ContextSnapshot snapshot,
        IReadOnlyList<TextScoringWorkItem> workItems,
        CancellationToken ct = default)
    {
        var useMvpRuntime = _options.UseMvpRuntime;
        LogModeIfChanged(useMvpRuntime);

        if (useMvpRuntime)
            return _mvpTextAnswerScorer.ScoreBatchAsync(snapshot, workItems, ct);

        return _llmTextAnswerScorer.ScoreBatchAsync(snapshot, workItems, ct);
    }

    private void LogModeIfChanged(bool useMvpRuntime)
    {
        var current = useMvpRuntime ? 1 : 0;
        if (Interlocked.Exchange(ref _lastMode, current) == current)
            return;

        _logger.LogInformation(
            "文本评分模式已切换：{Mode}",
            useMvpRuntime ? "MVP 本地模式" : "真实 LLM 模式");
    }
}
