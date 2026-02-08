using System.Diagnostics.CodeAnalysis;

namespace LLMAssessment.Core.Models.SessionRuntime;

/// <summary>
///     建议触发点追踪器：按“每 N 题”产生 checkpoint，并保存最新/历史建议。
/// </summary>
internal sealed class SuggestionCheckpointTracker
{
    // 历史建议列表。
    private readonly List<SuggestionCheckpoint> _history = new(8);

    /// <summary>
    ///     每 N 题触发一次建议（0 表示关闭）。
    /// </summary>
    public int IntervalAnswers { get; private set; }

    /// <summary>
    ///     最近一次“应当请求建议”的 checkpoint（answeredCount）。
    /// </summary>
    public int LastRequestedCheckpoint { get; private set; }

    /// <summary>
    ///     最近一次“已完成建议写回”的 checkpoint。
    /// </summary>
    public int LastCompletedCheckpoint { get; private set; }

    /// <summary>
    ///     最近一次写回的建议。
    /// </summary>
    public SuggestionCheckpoint? Latest { get; private set; }

    /// <summary>
    ///     历史建议列表（只读）。
    /// </summary>
    public IReadOnlyList<SuggestionCheckpoint> History => _history;

    /// <summary>
    ///     是否存在待处理的建议请求（Requested > Completed）。
    /// </summary>
    public bool HasPendingRequest => LastRequestedCheckpoint > LastCompletedCheckpoint;

    /// <summary>
    ///     配置触发间隔。
    /// </summary>
    /// <param name="intervalAnswers">间隔题数</param>
    public void ConfigureInterval(int intervalAnswers)
    {
        IntervalAnswers = intervalAnswers < 0 ? 0 : intervalAnswers;
    }

    /// <summary>
    ///     观察已答题数量变化，满足触发条件则更新 LastRequestedCheckpoint。
    /// </summary>
    /// <param name="answeredCount">当前已答题数量</param>
    public void ObserveAnsweredCount(int answeredCount)
    {
        if (IntervalAnswers <= 0) return;
        if (answeredCount <= 0) return;
        if (answeredCount % IntervalAnswers != 0) return;
        if (answeredCount <= LastRequestedCheckpoint) return;

        LastRequestedCheckpoint = answeredCount;
    }

    /// <summary>
    ///     追加建议内容，并更新最新/历史状态。
    /// </summary>
    /// <param name="checkpoint">建议对应的题数 checkpoint</param>
    /// <param name="text">建议文本</param>
    /// <param name="nowUtc">当前时间（UTC）</param>
    /// <param name="error">失败原因</param>
    public bool TryAppend(int checkpoint, string text, DateTimeOffset nowUtc, [NotNullWhen(false)] out string? error)
    {
        error = null;

        if (checkpoint <= 0)
        {
            error = "checkpoint 必须为正整数";
            return false;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "建议内容不能为空";
            return false;
        }

        if (checkpoint <= LastCompletedCheckpoint)
        {
            error = $"建议已过期：checkpoint={checkpoint} <= LastCompletedCheckpoint={LastCompletedCheckpoint}";
            return false;
        }

        var suggestion = new SuggestionCheckpoint(checkpoint, text, nowUtc);
        Latest = suggestion;
        _history.Add(suggestion);

        LastCompletedCheckpoint = checkpoint;
        return true;
    }
}