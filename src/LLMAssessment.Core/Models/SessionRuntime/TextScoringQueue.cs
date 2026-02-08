namespace LLMAssessment.Core.Models.SessionRuntime;

/// <summary>
///     文本题评分队列：记录待评分与进行中的答题记录 ID。
/// </summary>
internal sealed class TextScoringQueue
{
    // 进行中记录集合（已派发，未完成）。
    private readonly HashSet<long> _inFlight = new();

    // 待评分队列（先进先出）。
    private readonly Queue<long> _pending = new();

    /// <summary>
    ///     待评分数量。
    /// </summary>
    public int PendingCount => _pending.Count;

    /// <summary>
    ///     进行中数量。
    /// </summary>
    public int InFlightCount => _inFlight.Count;

    /// <summary>
    ///     入队等待评分。
    /// </summary>
    /// <param name="answerRecordId">答题记录 ID</param>
    public void Enqueue(long answerRecordId)
    {
        if (answerRecordId <= 0)
            throw new ArgumentOutOfRangeException(nameof(answerRecordId), "answerRecordId 必须为正整数");

        if (_inFlight.Contains(answerRecordId))
            return;

        _pending.Enqueue(answerRecordId);
    }

    /// <summary>
    ///     取出一批待评分项，并标记为进行中（避免重复派发）。
    /// </summary>
    /// <param name="maxCount">最大数量</param>
    public IReadOnlyList<long> TakeBatch(int maxCount)
    {
        if (maxCount <= 0 || _pending.Count == 0)
            return Array.Empty<long>();

        var batch = new List<long>(Math.Min(maxCount, _pending.Count));

        while (batch.Count < maxCount && _pending.Count > 0)
        {
            var id = _pending.Dequeue();
            if (!_inFlight.Add(id)) continue;
            batch.Add(id);
        }

        return batch;
    }

    /// <summary>
    ///     标记评分完成。
    /// </summary>
    /// <param name="answerRecordId">答题记录 ID</param>
    public void MarkCompleted(long answerRecordId)
    {
        _inFlight.Remove(answerRecordId);
    }

    /// <summary>
    ///     标记评分失败。
    /// </summary>
    /// <param name="answerRecordId">答题记录 ID</param>
    public void MarkFailed(long answerRecordId)
    {
        _inFlight.Remove(answerRecordId);
    }

    /// <summary>
    ///     从持久化快照恢复队列状态。
    /// </summary>
    /// <param name="pending">待评分 ID</param>
    /// <param name="inFlight">进行中 ID</param>
    public void Load(IReadOnlyList<long> pending, IReadOnlyList<long>? inFlight = null)
    {
        ArgumentNullException.ThrowIfNull(pending);

        _pending.Clear();
        _inFlight.Clear();

        if (inFlight is not null)
            foreach (var id in inFlight.Where(id => id > 0))
                _inFlight.Add(id);

        foreach (var id in pending.Where(id => id > 0))
            _pending.Enqueue(id);
    }
}