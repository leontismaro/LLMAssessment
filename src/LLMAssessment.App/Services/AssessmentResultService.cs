using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models.SessionResults;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.App.Services;

/// <summary>
///     测评结果应用服务：优先读缓存，不命中则按会话快照生成并落库。
/// </summary>
public sealed class AssessmentResultService : IAssessmentResultService
{
    private readonly ILogger<AssessmentResultService> _logger;
    private readonly IAssessmentResultStore _resultStore;
    private readonly RuntimeAssessmentResultGenerator _runtimeAssessmentResultGenerator;
    private readonly ISessionStore _sessionStore;

    public AssessmentResultService(
        ISessionStore sessionStore,
        IAssessmentResultStore resultStore,
        RuntimeAssessmentResultGenerator runtimeAssessmentResultGenerator,
        ILogger<AssessmentResultService> logger)
    {
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _resultStore = resultStore ?? throw new ArgumentNullException(nameof(resultStore));
        _runtimeAssessmentResultGenerator = runtimeAssessmentResultGenerator ??
                                            throw new ArgumentNullException(nameof(runtimeAssessmentResultGenerator));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<SessionAssessmentResult> GetOrGenerateAsync(
        string sessionId,
        bool forceRegenerate = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        await _sessionStore.EnsureSchemaAsync(ct).ConfigureAwait(false);
        await _resultStore.EnsureSchemaAsync(ct).ConfigureAwait(false);

        if (!forceRegenerate)
        {
            var existing = await _resultStore.LoadAsync(sessionId, ct).ConfigureAwait(false);
            if (existing is not null)
                return existing;
        }

        var snapshot = await _sessionStore.LoadAsync(sessionId, ct).ConfigureAwait(false);
        if (snapshot is null)
            throw new KeyNotFoundException($"未找到会话快照：SessionId={sessionId}");

        var result = await _runtimeAssessmentResultGenerator.GenerateAsync(snapshot, ct).ConfigureAwait(false);
        await _resultStore.SaveAsync(result, ct).ConfigureAwait(false);
        var sectionCount = result.Sections?.Count ?? 0;

        _logger.LogInformation(
            "测评结果已生成并持久化 SessionId={SessionId} TemplateId={TemplateId} Source={Source} Sections={Sections}",
            result.SessionId,
            result.TemplateId,
            result.Source,
            sectionCount);

        return result;
    }
}
