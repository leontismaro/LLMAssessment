using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.SessionRuntime;
using LLMAssessment.Infrastructure.Llm;
using LLMAssessment.Infrastructure.Mock;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Infrastructure.Runtime;

/// <summary>
///     运行时题源路由器：根据配置在真实 LLM 与 MVP 题源之间切换。
/// </summary>
public sealed class RuntimeQuestionSource : IQuestionSource
{
    private readonly LlmQuestionSource _llmQuestionSource;
    private readonly ILogger<RuntimeQuestionSource> _logger;
    private readonly MvpQuestionSource _mvpQuestionSource;
    private readonly SystemLlmOptions _options;
    private int _lastMode = -1;

    public RuntimeQuestionSource(
        LlmQuestionSource llmQuestionSource,
        MvpQuestionSource mvpQuestionSource,
        IOptions<SystemLlmOptions> options,
        ILogger<RuntimeQuestionSource> logger)
    {
        _llmQuestionSource = llmQuestionSource ?? throw new ArgumentNullException(nameof(llmQuestionSource));
        _mvpQuestionSource = mvpQuestionSource ?? throw new ArgumentNullException(nameof(mvpQuestionSource));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public Task<List<Question>> FetchBatchAsync(
        int batchSize,
        ContextSnapshot snapshot,
        bool usePlugin,
        CancellationToken cancellationToken)
    {
        var useMvpRuntime = _options.UseMvpRuntime;
        LogModeIfChanged(useMvpRuntime);

        if (useMvpRuntime)
            return _mvpQuestionSource.FetchBatchAsync(batchSize, snapshot, false, cancellationToken);

        return _llmQuestionSource.FetchBatchAsync(batchSize, snapshot, usePlugin, cancellationToken);
    }

    private void LogModeIfChanged(bool useMvpRuntime)
    {
        var current = useMvpRuntime ? 1 : 0;
        if (Interlocked.Exchange(ref _lastMode, current) == current)
            return;

        _logger.LogInformation(
            "题目生成模式已切换：{Mode}",
            useMvpRuntime ? "MVP 本地模式" : "真实 LLM 模式");
    }
}
