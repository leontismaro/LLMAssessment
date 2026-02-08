using LLMAssessment.Core.Models;

namespace LLMAssessment.Core.Services;

/// <summary>
///     题目 ID 分配器：将上游批次题目 Id 覆写为会话内稳定递增编号。
/// </summary>
internal sealed class QuestionIdAssigner
{
    private readonly string _sessionId;
    private int _sequence;

    public QuestionIdAssigner(string sessionId, int initialSequence = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentOutOfRangeException.ThrowIfNegative(initialSequence);

        _sessionId = sessionId;
        _sequence = initialSequence;
    }

    /// <summary>
    ///     对齐题目序号（仅向前推进，不回退）。
    /// </summary>
    /// <param name="issuedSequence">当前已发放最大题号序列</param>
    public void Align(int issuedSequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(issuedSequence);

        if (_sequence >= issuedSequence)
            return;

        _sequence = issuedSequence;
    }

    /// <summary>
    ///     覆写批次题目的 Id，返回新列表（不修改原集合）。
    /// </summary>
    public List<Question> Assign(IReadOnlyList<Question> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);

        if (batch.Count == 0)
            return [];

        var updated = new List<Question>(batch.Count);
        foreach (var question in batch)
        {
            var id = $"{_sessionId}_q{++_sequence:D3}";
            updated.Add(question with { Id = id });
        }

        return updated;
    }
}