using LLMAssessment.Core.Models.SessionResults;

namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     测评结果应用服务：读取缓存结果或按会话快照生成结果。
/// </summary>
public interface IAssessmentResultService
{
    /// <summary>
    ///     读取已有结果；若不存在则基于会话生成并持久化。
    /// </summary>
    Task<SessionAssessmentResult> GetOrGenerateAsync(
        string sessionId,
        bool forceRegenerate = false,
        CancellationToken ct = default);
}
