using System.Diagnostics.CodeAnalysis;
using LLMAssessment.Models;

namespace LLMAssessment.Models.SessionRuntime;

/// <summary>
///     答题事实日志：追加写入、去重索引与按 ID 查询。
/// </summary>
internal sealed class AnswerLog
{
    // 题目 ID -> 记录 ID 的索引，用于去重与快速定位。
    private readonly Dictionary<string, long> _indexByQuestionId = new(StringComparer.Ordinal);

    // 事实记录列表（保持追加顺序）。
    private readonly List<AnswerLogEntry> _records = new(128);

    // 自增记录 ID。
    private long _nextId = 1;

    /// <summary>
    ///     已记录的条目数量。
    /// </summary>
    public int Count => _records.Count;

    /// <summary>
    ///     只读记录列表。
    /// </summary>
    public IReadOnlyList<AnswerLogEntry> Records => _records;

    /// <summary>
    ///     判断指定题目是否已作答。
    /// </summary>
    /// <param name="questionId">题目 ID</param>
    public bool ContainsQuestionId(string questionId)
    {
        return _indexByQuestionId.ContainsKey(questionId);
    }

    /// <summary>
    ///     追加一条作答记录。
    /// </summary>
    /// <param name="question">题目</param>
    /// <param name="answer">用户答案</param>
    /// <param name="presentedAtUtc">题目展示时间（UTC）</param>
    /// <param name="answeredAtUtc">作答时间（UTC）</param>
    /// <param name="elapsedMs">作答耗时（毫秒）</param>
    public AnswerLogEntry Append(
        Question question,
        UserAnswer answer,
        DateTimeOffset presentedAtUtc,
        DateTimeOffset answeredAtUtc,
        long elapsedMs)
    {
        var id = _nextId++;
        var record = new AnswerLogEntry(
            id,
            question,
            answer,
            presentedAtUtc,
            answeredAtUtc,
            elapsedMs);

        _records.Add(record);
        _indexByQuestionId[question.Id] = id;
        return record;
    }

    /// <summary>
    ///     根据记录 ID 查找作答记录。
    /// </summary>
    /// <param name="answerRecordId">答题记录 ID</param>
    /// <param name="record">输出的记录</param>
    public bool TryGetById(long answerRecordId, [NotNullWhen(true)] out AnswerLogEntry? record)
    {
        record = _records.FirstOrDefault(r => r.Id == answerRecordId);
        return record is not null;
    }
}
