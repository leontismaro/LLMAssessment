using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.App.Services;

/// <summary>
///     首页数据的内存实现，用于 UI 开发阶段的本地演示。
/// </summary>
public sealed class InMemoryHomeDataService : IHomeDataService
{
    private readonly object _syncRoot = new();
    private readonly List<SessionSummary> _sessions;
    private readonly List<SystemTemplateEntry> _templates;
    private readonly List<UserTemplateEntry> _userTemplates;

    public InMemoryHomeDataService()
    {
        _templates =
        [
            new SystemTemplateEntry("MBTI_V1", "MBTI 职业倾向", "基于 MBTI 维度生成多轮题目，输出类型倾向。"),
            new SystemTemplateEntry("BigFive_V1", "大五人格", "从开放性、尽责性、外向性、宜人性、情绪稳定性进行评估。"),
            new SystemTemplateEntry("Career_V1", "职业画像", "聚焦职业动机、风格偏好与发展建议。")
        ];

        _userTemplates =
        [
            new UserTemplateEntry(
                "USR_MBTI_TECH_V1",
                "技术团队沟通风格",
                "聚焦团队沟通冲突、反馈偏好与协作节奏的自定义测评。",
                DateTimeOffset.UtcNow.AddDays(-2)),
            new UserTemplateEntry(
                "USR_CAREER_SWITCH_V1",
                "转岗决策画像",
                "围绕风险承受度、成长预期与工作价值观的转岗评估模板。",
                DateTimeOffset.UtcNow.AddDays(-6)),
            new UserTemplateEntry(
                "USR_RELATION_REFLECT_V1",
                "关系反思问卷",
                "用于复盘亲密关系沟通模式与情绪触发点的模板。",
                DateTimeOffset.UtcNow.AddDays(-13))
        ];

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
    public IReadOnlyList<SessionSummary> GetRecentSessions(int take)
    {
        if (take <= 0)
            return Array.Empty<SessionSummary>();

        lock (_syncRoot)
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
        lock (_syncRoot)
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
        lock (_syncRoot)
        {
            return _templates.ToArray();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<UserTemplateEntry> GetUserTemplates()
    {
        lock (_syncRoot)
        {
            return _userTemplates
                .OrderByDescending(template => template.LastUpdatedAtUtc)
                .ToArray();
        }
    }

    /// <inheritdoc />
    public void UpsertUserTemplate(UserTemplateEntry template)
    {
        ArgumentNullException.ThrowIfNull(template);

        lock (_syncRoot)
        {
            var index = _userTemplates.FindIndex(
                existing => string.Equals(existing.TemplateId, template.TemplateId, StringComparison.OrdinalIgnoreCase));

            if (index >= 0)
                _userTemplates[index] = template;
            else
                _userTemplates.Insert(0, template);
        }
    }

    /// <inheritdoc />
    public SessionSummary CreateSessionFromTemplate(
        SystemTemplateEntry template,
        AssessmentConfig config,
        UserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(profile);

        lock (_syncRoot)
        {
            var now = DateTimeOffset.UtcNow;
            var session = new SessionSummary(
                $"sess-{now:yyyyMMddHHmmss}",
                template.TemplateId,
                template.DisplayName,
                $"{template.DisplayName} · {config.QuestionCount}题",
                now,
                0);

            _sessions.Insert(0, session);
            return session;
        }
    }
}
