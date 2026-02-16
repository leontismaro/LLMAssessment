using System.Collections.Immutable;
using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.TemplateCatalog;
using LLMAssessment.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.App.Services;

/// <summary>
///     测评会话协调器：管理当前活动会话并协调答题流程。
/// </summary>
public sealed class AssessmentSessionCoordinator : IAssessmentSessionCoordinator
{
    private readonly IAssessmentCatalog _assessmentCatalog;
    private readonly ILogger<AssessmentSessionCoordinator> _logger;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly IServiceProvider _serviceProvider;
    private readonly SessionFactory _sessionFactory;

    private ActiveSessionEntry? _activeSession;

    public AssessmentSessionCoordinator(
        IAssessmentCatalog assessmentCatalog,
        SessionFactory sessionFactory,
        IServiceProvider serviceProvider,
        ILogger<AssessmentSessionCoordinator> logger)
    {
        _assessmentCatalog = assessmentCatalog ?? throw new ArgumentNullException(nameof(assessmentCatalog));
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<AssessmentSessionState> StartAsync(CreateSessionDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var version = await ResolveSystemTemplateVersionAsync(draft.Template.TemplateId, ct).ConfigureAwait(false);

        var sessionId = CreateSessionId();
        var plan = new SessionPlan(
            sessionId,
            version.AssessmentDefinition,
            draft.Config,
            draft.Profile,
            DateTime.UtcNow,
            version.AssessmentVersionId);

        var options = BuildSessionOptions();
        var source = _serviceProvider.GetRequiredService<IQuestionSource>();
        var session = _sessionFactory.Create(plan, source, options);

        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            session.Start();
            _ = await session.GetQuestionAsync(ct).ConfigureAwait(false);

            var nextActive = new ActiveSessionEntry(
                session,
                version.AssessmentId,
                version.DisplayName,
                draft.Config.QuestionCount);

            var previous = _activeSession;
            _activeSession = nextActive;

            if (previous is not null)
                await DisposeEntryAsync(previous).ConfigureAwait(false);

            _logger.LogInformation(
                "会话创建成功 SessionId={SessionId} Template={TemplateId}",
                sessionId,
                version.AssessmentId);

            return nextActive.ToState();
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<AssessmentSessionState> SubmitAnswerAsync(
        IReadOnlyList<string> values,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(values);

        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var entry = _activeSession ?? throw new InvalidOperationException("当前没有活动会话。");

            if (entry.Session.Status == SessionState.Completed)
                return entry.ToState();

            var runtimeState = entry.Session.GetRuntimeState();
            var currentQuestion = runtimeState.CurrentQuestion
                                  ?? throw new InvalidOperationException("当前没有可提交答案的题目。");

            var payload = values.Count == 0
                ? ImmutableArray<string>.Empty
                : values.Select(value => value ?? string.Empty).ToImmutableArray();

            var answer = new UserAnswer(currentQuestion.Id, currentQuestion.Type, payload);
            await entry.Session.SubmitAnswerAsync(answer, ct).ConfigureAwait(false);

            runtimeState = entry.Session.GetRuntimeState();

            if (runtimeState.AnsweredCount >= entry.TargetQuestionCount)
            {
                if (entry.Session.Status != SessionState.Completed)
                    await entry.Session.CompleteAsync().ConfigureAwait(false);

                return entry.ToState();
            }

            if (runtimeState.CurrentQuestion is null)
                _ = await entry.Session.GetQuestionAsync(ct).ConfigureAwait(false);

            return entry.ToState();
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <inheritdoc />
    public bool TryGetState(out AssessmentSessionState? state)
    {
        var entry = _activeSession;
        if (entry is null)
        {
            state = null;
            return false;
        }

        state = entry.ToState();
        return true;
    }

    /// <inheritdoc />
    public async Task CompleteAsync(CancellationToken ct = default)
    {
        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var entry = _activeSession;
            if (entry is null)
                return;

            _activeSession = null;
            await DisposeEntryAsync(entry).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private async Task DisposeEntryAsync(ActiveSessionEntry entry)
    {
        if (entry.Session.Status != SessionState.Completed)
            await entry.Session.CompleteAsync().ConfigureAwait(false);

        await entry.Session.DisposeAsync().ConfigureAwait(false);
    }

    private async Task<TemplateVersionDetail> ResolveSystemTemplateVersionAsync(
        string templateId,
        CancellationToken ct)
    {
        var summaries = await _assessmentCatalog
            .ListSystemTemplateVersionSummariesAsync(ct)
            .ConfigureAwait(false);

        var summary = summaries.FirstOrDefault(item =>
            string.Equals(item.AssessmentId, templateId, StringComparison.OrdinalIgnoreCase));

        if (summary is null)
            throw new KeyNotFoundException($"未找到系统模板：{templateId}");

        var detail = await _assessmentCatalog
            .GetAssessmentVersionAsync(summary.AssessmentVersionId, ct)
            .ConfigureAwait(false);

        return detail ?? throw new KeyNotFoundException(
            $"未找到模板版本详情：assessment_version_id={summary.AssessmentVersionId}");
    }

    private static SessionOptions BuildSessionOptions()
    {
        var options = new SessionOptions
        {
            QueueCapacity = 20,
            BatchSize = 10,
            ProducerMaxRetries = 3,
            UsePlugin = true
        };
        options.ValidateOrThrow();
        return options;
    }

    private static string CreateSessionId()
    {
        return $"sess-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}"[..32];
    }

    private sealed class ActiveSessionEntry
    {
        public ActiveSessionEntry(
            AssessmentSession session,
            string templateId,
            string templateName,
            int targetQuestionCount)
        {
            Session = session;
            TemplateId = templateId;
            TemplateName = templateName;
            TargetQuestionCount = targetQuestionCount;
        }

        public AssessmentSession Session { get; }
        public string TemplateId { get; }
        public string TemplateName { get; }
        public int TargetQuestionCount { get; }

        public AssessmentSessionState ToState()
        {
            var runtimeState = Session.GetRuntimeState();
            var status = Session.Status;

            return new AssessmentSessionState(
                Session.SessionId,
                TemplateId,
                TemplateName,
                runtimeState.CurrentQuestion,
                runtimeState.AnsweredCount,
                TargetQuestionCount,
                status,
                status == SessionState.Completed);
        }
    }
}
