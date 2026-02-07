using LLMAssessment.Models.Configuration;
using LLMAssessment.Models.Dto;
using LLMAssessment.Models.Enums;
using LLMAssessment.Models.SessionRuntime;

namespace LLMAssessment.Models.SessionPersistence;

/// <summary>
///     会话持久化快照。
/// </summary>
public sealed record SessionSnapshot(
    int SchemaVersion,
    string SessionId,
    SessionState Status,
    SessionPlan Plan,
    SessionOptions Options,
    SessionMetadataSnapshot Metadata,
    Question? CurrentQuestion,
    DateTimeOffset? CurrentPresentedAtUtc,
    int IssuedQuestionSequence,
    IReadOnlyList<SessionAnswerSnapshot> Answers,
    DateTimeOffset SavedAtUtc);

/// <summary>
///     会话元数据快照。
/// </summary>
public sealed record SessionMetadataSnapshot(
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastActiveAtUtc,
    DateTimeOffset? EndedAtUtc);

/// <summary>
///     作答记录快照。
/// </summary>
public sealed record SessionAnswerSnapshot(
    long AnswerRecordId,
    Question Question,
    UserAnswer Answer,
    DateTimeOffset PresentedAtUtc,
    DateTimeOffset AnsweredAtUtc,
    long ElapsedMs,
    AnswerScoringStatus ScoringStatus,
    string? Feedback,
    IReadOnlyDictionary<string, double>? ScoreDelta);
