namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     首页数据服务：会话列表与模板入口。
/// </summary>
public interface IHomeDataService
{
    /// <summary>
    ///     获取已答过题的会话摘要列表（按最近活跃时间降序）。
    /// </summary>
    IReadOnlyList<SessionSummary> GetAnsweredSessions();

    /// <summary>
    ///     获取可用于创建会话的系统模板入口。
    /// </summary>
    IReadOnlyList<SystemTemplateEntry> GetSystemTemplates();

    /// <summary>
    ///     基于系统模板创建新会话。
    /// </summary>
    SessionSummary CreateSessionFromTemplate(SystemTemplateEntry template);
}
