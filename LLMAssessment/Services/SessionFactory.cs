using LLMAssessment.Abstractions;
using LLMAssessment.Models.Configuration;
using LLMAssessment.Models.Dto;
using LLMAssessment.Models.SessionRuntime;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.Services;

/// <summary>
///     会话工厂：负责组装依赖并创建 AssessmentSession。
/// </summary>
public sealed class SessionFactory
{
    private readonly ILoggerFactory _loggerFactory;

    public SessionFactory(ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _loggerFactory = loggerFactory;
    }

    public AssessmentSession Create(
        SessionPlan plan,
        IQuestionSource source,
        SessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);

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

        session = new AssessmentSession(plan, producer, sessionLogger);
        return session;
    }
}
