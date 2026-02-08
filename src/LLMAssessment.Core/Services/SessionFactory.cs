using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.SessionRuntime;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.Core.Services;

/// <summary>
///     会话工厂：负责组装依赖并创建/恢复 AssessmentSession。
/// </summary>
public sealed class SessionFactory
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ISessionStore? _sessionStore;

    public SessionFactory(
        ILoggerFactory loggerFactory,
        ISessionStore? sessionStore = null)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _loggerFactory = loggerFactory;
        _sessionStore = sessionStore;
    }

    public AssessmentSession Create(
        SessionPlan plan,
        IQuestionSource source,
        SessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);

        options.ValidateOrThrow();

        var sessionLogger = _loggerFactory.CreateLogger<AssessmentSession>();
        var producerLogger = _loggerFactory.CreateLogger<QuestionProducer>();

        AssessmentSession? session = null;

        ContextSnapshot SnapshotProvider()
        {
            if (session is null)
                throw new InvalidOperationException("会话尚未初始化，无法获取快照。");
            return session.GetSnapshotSafe();
        }

        var producer = new QuestionProducer(
            source,
            options,
            producerLogger,
            ex => session?.HandleProducerFault(ex),
            SnapshotProvider);

        session = new AssessmentSession(
            plan,
            options,
            producer,
            sessionLogger,
            _sessionStore);

        return session;
    }

    /// <summary>
    ///     从持久化快照恢复会话。
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="source">题目源</param>
    /// <param name="ct">取消令牌</param>
    public async Task<AssessmentSession> RestoreAsync(
        string sessionId,
        IQuestionSource source,
        CancellationToken ct = default)
    {
        if (_sessionStore is null)
            throw new InvalidOperationException("未配置 ISessionStore，无法恢复会话。");

        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(source);

        var snapshot = await _sessionStore.LoadAsync(sessionId, ct).ConfigureAwait(false);
        if (snapshot is null)
            throw new KeyNotFoundException($"未找到会话快照：SessionId={sessionId}");

        snapshot.Options.ValidateOrThrow();

        var sessionLogger = _loggerFactory.CreateLogger<AssessmentSession>();
        var producerLogger = _loggerFactory.CreateLogger<QuestionProducer>();

        var context = new SessionContext();
        context.RestoreFromSnapshot(snapshot);

        var restoredStatus = snapshot.Status switch
        {
            SessionState.InProgress => SessionState.Suspended,
            SessionState.Suspended => SessionState.Suspended,
            SessionState.NotStarted => SessionState.NotStarted,
            SessionState.Completed => SessionState.Completed,
            SessionState.Faulted => SessionState.Faulted,
            _ => SessionState.Suspended
        };

        AssessmentSession? session = null;

        ContextSnapshot SnapshotProvider()
        {
            if (session is null)
                throw new InvalidOperationException("会话尚未初始化，无法获取快照。");
            return session.GetSnapshotSafe();
        }

        var producer = new QuestionProducer(
            source,
            snapshot.Options,
            producerLogger,
            ex => session?.HandleProducerFault(ex),
            SnapshotProvider);

        session = new AssessmentSession(
            snapshot.Plan,
            snapshot.Options,
            producer,
            sessionLogger,
            _sessionStore,
            context,
            restoredStatus);

        return session;
    }
}