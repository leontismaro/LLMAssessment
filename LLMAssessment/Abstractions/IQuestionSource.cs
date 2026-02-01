using LLMAssessment.Models;

namespace LLMAssessment.Abstractions;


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
    /// <param name="cancellationToken">取消令牌</param>
    Task<List<Question>> FetchBatchAsync(
        int batchSize,
        CancellationToken cancellationToken);
}