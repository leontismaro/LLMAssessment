using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.SessionRuntime;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     题目生产源接口。
/// </summary>
public interface IQuestionSource
{
    /// <summary>
    ///     获取下一批数据。
    /// </summary>
    /// <param name="batchSize">批次数量</param>
    /// <param name="snapshot">会话快照</param>
    /// <param name="usePlugin">是否启用工具插件模式（true=工具调用，false=纯文本 JSON）</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task<List<Question>> FetchBatchAsync(
        int batchSize,
        ContextSnapshot snapshot,
        bool usePlugin,
        CancellationToken cancellationToken);
}