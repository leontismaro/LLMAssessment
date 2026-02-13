using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     首页数据服务：会话列表与模板入口。
/// </summary>
public interface IHomeDataService
{
    /// <summary>
    ///     获取最近会话（按最近活跃时间降序）。
    /// </summary>
    IReadOnlyList<SessionSummary> GetRecentSessions(int take);

    /// <summary>
    ///     获取按模板聚合后的会话分组。
    /// </summary>
    IReadOnlyList<TemplateSessionGroup> GetSessionGroups();

    /// <summary>
    ///     获取可用于创建会话的系统模板入口。
    /// </summary>
    IReadOnlyList<SystemTemplateEntry> GetSystemTemplates();

    /// <summary>
    ///     获取当前用户创建的模板列表。
    /// </summary>
    IReadOnlyList<UserTemplateEntry> GetUserTemplates();

    /// <summary>
    ///     新增或更新一个用户模板条目。
    /// </summary>
    void UpsertUserTemplate(UserTemplateEntry template);

    /// <summary>
    ///     基于系统模板创建新会话。
    /// </summary>
    SessionSummary CreateSessionFromTemplate(
        SystemTemplateEntry template,
        AssessmentConfig config,
        UserProfile profile);
}
