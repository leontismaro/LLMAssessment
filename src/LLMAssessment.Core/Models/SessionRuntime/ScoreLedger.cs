using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.Core.Models.SessionRuntime;

/// <summary>
///     计分账本：维护会话的累计分数，并支持按答题记录幂等/替换式更新。
/// </summary>
internal sealed class ScoreLedger
{
    // 记录 ID -> 已应用的计分增量，用于替换式回滚。
    private readonly Dictionary<long, ScoreDelta> _applied = new();

    // 题型 -> 已答数量。
    private readonly Dictionary<QuestionType, int> _questionTypeCounts = new();

    // scoreKey -> 累计分值。
    private readonly Dictionary<string, double> _totals = new(StringComparer.Ordinal);

    /// <summary>
    ///     累计分值（按 scoreKey）。
    /// </summary>
    public IReadOnlyDictionary<string, double> Totals => _totals;

    /// <summary>
    ///     各题型已答数量。
    /// </summary>
    public IReadOnlyDictionary<QuestionType, int> QuestionTypeCounts => _questionTypeCounts;

    /// <summary>
    ///     已应用计分增量（按记录 ID）。
    /// </summary>
    public IReadOnlyDictionary<long, ScoreDelta> Applied => _applied;

    /// <summary>
    ///     最近一次更新时间（UTC）。
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    /// <summary>
    ///     增加题型计数。
    /// </summary>
    /// <param name="type">题目类型</param>
    public void IncrementQuestionType(QuestionType type)
    {
        _questionTypeCounts.TryGetValue(type, out var count);
        _questionTypeCounts[type] = count + 1;
    }

    /// <summary>
    ///     应用某次作答的计分增量。若该记录已有旧增量，将先回滚再应用新增量。
    /// </summary>
    /// <param name="answerRecordId">答题记录 ID</param>
    /// <param name="delta">计分增量</param>
    /// <param name="nowUtc">当前时间（UTC）</param>
    public void Apply(long answerRecordId, ScoreDelta delta, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(delta);

        if (_applied.TryGetValue(answerRecordId, out var existing))
            ApplyDelta(existing.Deltas, true);

        if (delta.IsEmpty)
        {
            _applied.Remove(answerRecordId);
            UpdatedAtUtc = nowUtc;
            return;
        }

        ApplyDelta(delta.Deltas, false);
        _applied[answerRecordId] = delta;
        UpdatedAtUtc = nowUtc;
    }

    /// <summary>
    ///     查询某条记录是否已有应用的计分增量。
    /// </summary>
    /// <param name="answerRecordId">答题记录 ID</param>
    /// <param name="delta">计分增量</param>
    public bool TryGetAppliedDelta(long answerRecordId, out ScoreDelta? delta)
    {
        var ok = _applied.TryGetValue(answerRecordId, out var value);
        delta = value;
        return ok;
    }

    /// <summary>
    ///     从持久化快照恢复账本状态。
    /// </summary>
    /// <param name="totals">累计分值</param>
    /// <param name="questionTypeCounts">题型计数</param>
    /// <param name="applied">已应用增量</param>
    /// <param name="updatedAtUtc">更新时间</param>
    public void Load(
        IReadOnlyDictionary<string, double> totals,
        IReadOnlyDictionary<QuestionType, int> questionTypeCounts,
        IReadOnlyDictionary<long, ScoreDelta> applied,
        DateTimeOffset updatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentNullException.ThrowIfNull(questionTypeCounts);
        ArgumentNullException.ThrowIfNull(applied);

        _totals.Clear();
        foreach (var (key, value) in totals)
            _totals[key] = value;

        _questionTypeCounts.Clear();
        foreach (var (type, count) in questionTypeCounts)
            _questionTypeCounts[type] = count;

        _applied.Clear();
        foreach (var (recordId, delta) in applied)
            _applied[recordId] = delta;

        UpdatedAtUtc = updatedAtUtc;
    }

    /// <summary>
    ///     应用增量字典（支持反向回滚）。
    /// </summary>
    /// <param name="deltas">增量字典</param>
    /// <param name="negate">是否回滚（取反）</param>
    private void ApplyDelta(IReadOnlyDictionary<string, double> deltas, bool negate)
    {
        foreach (var (key, value) in deltas)
        {
            _totals.TryGetValue(key, out var current);
            _totals[key] = current + (negate ? -value : value);
        }
    }
}