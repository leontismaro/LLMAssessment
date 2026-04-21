using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.SessionPersistence;
using LLMAssessment.Core.Models.SessionResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LLMAssessment.App.Services;

/// <summary>
///     运行时结果生成路由器：按配置在 LLM 与 MVP 之间切换。
/// </summary>
public sealed class RuntimeAssessmentResultGenerator
{
    private readonly LlmAssessmentResultGenerator _llmAssessmentResultGenerator;
    private readonly ILogger<RuntimeAssessmentResultGenerator> _logger;
    private readonly MvpAssessmentResultGenerator _mvpAssessmentResultGenerator;
    private readonly SystemLlmOptions _options;
    private int _lastMode = -1;

    public RuntimeAssessmentResultGenerator(
        LlmAssessmentResultGenerator llmAssessmentResultGenerator,
        MvpAssessmentResultGenerator mvpAssessmentResultGenerator,
        IOptions<SystemLlmOptions> options,
        ILogger<RuntimeAssessmentResultGenerator> logger)
    {
        _llmAssessmentResultGenerator =
            llmAssessmentResultGenerator ?? throw new ArgumentNullException(nameof(llmAssessmentResultGenerator));
        _mvpAssessmentResultGenerator =
            mvpAssessmentResultGenerator ?? throw new ArgumentNullException(nameof(mvpAssessmentResultGenerator));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    ///     生成会话结果。
    /// </summary>
    public Task<SessionAssessmentResult> GenerateAsync(
        SessionSnapshot snapshot,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var useMvpRuntime = _options.UseMvpRuntime;
        LogModeIfChanged(useMvpRuntime);

        if (useMvpRuntime)
            return Task.FromResult(_mvpAssessmentResultGenerator.Generate(snapshot));

        return _llmAssessmentResultGenerator.GenerateAsync(snapshot, ct);
    }

    private void LogModeIfChanged(bool useMvpRuntime)
    {
        var current = useMvpRuntime ? 1 : 0;
        if (Interlocked.Exchange(ref _lastMode, current) == current)
            return;

        _logger.LogInformation(
            "结果生成模式已切换：{Mode}",
            useMvpRuntime ? "MVP 本地模式" : "真实 LLM 模式");
    }
}
