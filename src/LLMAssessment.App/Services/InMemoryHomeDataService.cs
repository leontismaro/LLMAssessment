using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.App.Services;

/// <summary>
///     首页数据服务：会话列表保留内存实现，模板列表改为读取 SQLite 模板目录。
/// </summary>
public sealed class InMemoryHomeDataService : IHomeDataService
{
    private readonly IAssessmentCatalog _assessmentCatalog;
    private readonly object _catalogInitSyncRoot = new();
    private readonly object _sessionSyncRoot = new();
    private readonly List<SessionSummary> _sessions;
    private bool _catalogReady;

    public InMemoryHomeDataService(IAssessmentCatalog assessmentCatalog)
    {
        _assessmentCatalog = assessmentCatalog ?? throw new ArgumentNullException(nameof(assessmentCatalog));

        _sessions =
        [
            new SessionSummary(
                "sess-20260208101500",
                "MBTI_V1",
                "MBTI 职业倾向",
                "MBTI 职业倾向",
                DateTimeOffset.UtcNow.AddMinutes(-22),
                24),
            new SessionSummary(
                "sess-20260208112000",
                "MBTI_V1",
                "MBTI 职业倾向",
                "MBTI 复测",
                DateTimeOffset.UtcNow.AddMinutes(-12),
                11),
            new SessionSummary(
                "sess-20260207183000",
                "BigFive_V1",
                "大五人格",
                "大五人格",
                DateTimeOffset.UtcNow.AddHours(-6),
                16),
            new SessionSummary(
                "sess-20260206102000",
                "Career_V1",
                "职业画像",
                "职业画像",
                DateTimeOffset.UtcNow.AddDays(-1),
                30)
        ];
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionSummary> GetAllSessions()
    {
        lock (_sessionSyncRoot)
        {
            return _sessions
                .Where(session => !session.IsArchived)
                .OrderByDescending(session => session.LastActiveAtUtc)
                .ToArray();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionSummary> GetRecentSessions(int take)
    {
        if (take <= 0)
            return Array.Empty<SessionSummary>();

        lock (_sessionSyncRoot)
        {
            return _sessions
                .Where(session => !session.IsArchived)
                .OrderByDescending(session => session.LastActiveAtUtc)
                .Take(take)
                .ToArray();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<TemplateSessionGroup> GetSessionGroups()
    {
        lock (_sessionSyncRoot)
        {
            return _sessions
                .Where(session => !session.IsArchived)
                .GroupBy(session => new { session.TemplateId, session.TemplateName })
                .Select(group => new TemplateSessionGroup(
                    group.Key.TemplateId,
                    group.Key.TemplateName,
                    group.OrderByDescending(session => session.LastActiveAtUtc).ToArray()))
                .OrderByDescending(group => group.Sessions[0].LastActiveAtUtc)
                .ToArray();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<SystemTemplateEntry> GetSystemTemplates()
    {
        EnsureCatalogReady();
        var summaries = _assessmentCatalog
            .ListSystemTemplateVersionSummariesAsync()
            .GetAwaiter()
            .GetResult();

        return summaries
            .Select(summary => new SystemTemplateEntry(
                summary.AssessmentId,
                summary.DisplayName,
                summary.Description))
            .ToArray();
    }

    /// <inheritdoc />
    public IReadOnlyList<UserTemplateEntry> GetUserTemplates()
    {
        EnsureCatalogReady();
        var summaries = _assessmentCatalog
            .ListUserTemplateVersionSummariesAsync(ResolveOwnerUserId())
            .GetAwaiter()
            .GetResult();

        return summaries
            .OrderByDescending(summary => summary.CreatedAtUtc)
            .Select(summary => new UserTemplateEntry(
                summary.AssessmentId,
                summary.DisplayName,
                summary.Description,
                summary.CreatedAtUtc))
            .ToArray();
    }

    /// <inheritdoc />
    public SessionSummary CreateSessionFromTemplate(
        SystemTemplateEntry template,
        AssessmentConfig config,
        UserProfile profile,
        string? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(profile);

        lock (_sessionSyncRoot)
        {
            var now = DateTimeOffset.UtcNow;
            var session = new SessionSummary(
                string.IsNullOrWhiteSpace(sessionId) ? $"sess-{now:yyyyMMddHHmmss}" : sessionId,
                template.TemplateId,
                template.DisplayName,
                $"{template.DisplayName} · {config.QuestionCount}题",
                now,
                0);

            _sessions.Insert(0, session);
            return session;
        }
    }

    /// <inheritdoc />
    public void DeleteSessions(IReadOnlyCollection<string> sessionIds)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);

        var ids = sessionIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

        if (ids.Count == 0)
            return;

        lock (_sessionSyncRoot)
        {
            _sessions.RemoveAll(session => ids.Contains(session.SessionId));
        }
    }

    /// <inheritdoc />
    public void DeleteAllSessions()
    {
        lock (_sessionSyncRoot)
        {
            _sessions.Clear();
        }
    }

    private void EnsureCatalogReady()
    {
        if (_catalogReady)
            return;

        lock (_catalogInitSyncRoot)
        {
            if (_catalogReady)
                return;

            _assessmentCatalog.EnsureSchemaAsync().GetAwaiter().GetResult();
            _assessmentCatalog.SeedSystemTemplatesAsync().GetAwaiter().GetResult();
            _catalogReady = true;
        }
    }

    private static string ResolveOwnerUserId()
    {
        var candidate = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(candidate))
            return candidate.Trim();

        return "local-user";
    }
}
