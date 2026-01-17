using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using LLMAssessment.Models.Dto;
using LLMAssessment.Models.Enums;

namespace LLMAssessment.Models;

/// <summary>
///     会话运行时上下文。
///     <para>
///         <b>核心职责：</b>
///         <list type="bullet">
///             <item>记录“题目-答案-时间”的事实轨迹</item>
///             <item>维护通用计分账本（不绑定具体测评模板）</item>
///             <item>跟踪文本题待 LLM 批量评分状态</item>
///             <item>按 N 题形成建议触发点（仅记录状态，不包含外部调用）</item>
///         </list>
///     </para>
///     <para>
///         设计为可变对象以支持增量更新；线程安全由外部 Session 保证（单线程串行写入）。
///     </para>
/// </summary>
public sealed class SessionContext
{
    public AnswerHistory Answers { get; } = new();
    public ScoreLedger Scores { get; } = new();
    public TextScoringTracker TextScoring { get; } = new();
    public SuggestionTracker Suggestions { get; } = new();
    public SessionMetadata Metadata { get; } = new();

    /// <summary>
    ///     当前展示给用户、等待提交答案的题目。
    /// </summary>
    public Question? CurrentQuestion { get; private set; }

    /// <summary>
    ///     当前题目展示时间（UTC）。
    /// </summary>
    public DateTimeOffset? CurrentPresentedAtUtc { get; private set; }

    /// <summary>
    ///     已答题数量
    /// </summary>
    public int AnsweredCount => Answers.Count;

    /// <summary>
    ///     生成会话上下文快照。
    /// </summary>
    /// <param name="plan">会话静态清单</param>
    public SessionContextSnapshot CreateSnapshot(SessionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var answerHistory = Answers.Records
            .Select(record => new AnsweredItem(
                record.Question,
                record.Answer,
                record.AnsweredAtUtc.UtcDateTime))
            .ToList();

        var scores = new ReadOnlyDictionary<string, double>(
            new Dictionary<string, double>(Scores.Totals, StringComparer.Ordinal));

        var questionTypeCounts = new ReadOnlyDictionary<QuestionType, int>(
            new Dictionary<QuestionType, int>(Scores.QuestionTypeCounts));

        return new SessionContextSnapshot(
            plan,
            CurrentQuestion,
            CurrentPresentedAtUtc,
            answerHistory,
            scores,
            questionTypeCounts,
            Metadata.CreatedAtUtc,
            Metadata.LastActiveAtUtc,
            Metadata.EndedAtUtc);
    }

    /// <summary>
    ///     更新最后活跃时间。
    /// </summary>
    public void Touch(DateTimeOffset nowUtc)
    {
        Metadata.Touch(nowUtc);
    }

    /// <summary>
    ///     标记已向用户展示下一题，开始计时。
    /// </summary>
    public void BeginQuestion(Question question, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(question);

        CurrentQuestion = question;
        CurrentPresentedAtUtc = nowUtc;
        Touch(nowUtc);
    }

    /// <summary>
    ///     清空当前题目指针
    /// </summary>
    public void ClearCurrentQuestion()
    {
        CurrentQuestion = null;
        CurrentPresentedAtUtc = null;
    }

    /// <summary>
    ///     提交答案：写入事实记录、同步选择题计分、文本题入队等待 LLM 评分
    /// </summary>
    public ValidationResult TrySubmitAnswer(UserAnswer answer, DateTimeOffset nowUtc, out long answerRecordId)
    {
        answerRecordId = 0;
        Touch(nowUtc);

        var currentQuestion = CurrentQuestion;
        var presentedAtUtc = CurrentPresentedAtUtc;

        if (currentQuestion is null || presentedAtUtc is null)
            return ValidationResult.Fail("当前没有待提交答案的题目（未展示题目或已被清空）");

        // 题内业务规则验证由 Question 聚合根负责
        var validation = currentQuestion.ValidateAnswer(answer);
        if (!validation) return validation;

        // 幂等保护：同一题不允许重复提交（可按需求调整为“允许覆盖”）
        if (Answers.ContainsQuestionId(currentQuestion.Id))
            return ValidationResult.Fail($"题目 '{currentQuestion.Id}' 已作答，不能重复提交");

        var elapsedMs = (long)(nowUtc - presentedAtUtc.Value).TotalMilliseconds;
        if (elapsedMs < 0) elapsedMs = 0;

        var record = Answers.Append(currentQuestion, answer, presentedAtUtc.Value, nowUtc, elapsedMs);
        answerRecordId = record.Id;

        Scores.IncrementQuestionType(currentQuestion.Type);

        // 选择题：同步计分；文本题：入队等待批量评分
        if (answer.IsEmpty)
        {
            record.MarkNotScored();
        }
        else if (currentQuestion.IsChoiceType)
        {
            var contribution = ScoreContribution.FromChoiceAnswer(currentQuestion, answer);
            if (contribution.IsEmpty)
            {
                record.MarkNotScored();
            }
            else
            {
                Scores.Apply(record.Id, contribution, nowUtc);
                record.MarkScored(null);
            }
        }
        else if (currentQuestion.IsTextType)
        {
            record.MarkPendingLlm();
            TextScoring.Enqueue(record.Id);
        }
        else
        {
            record.MarkNotScored();
        }

        // 建议触发点：仅记录“已到达某个 checkpoint”，外部可据此派发票据
        Suggestions.ObserveAnsweredCount(Answers.Count);

        ClearCurrentQuestion();
        return ValidationResult.Success();
    }

    /// <summary>
    ///     回写文本题评分结果：以“替换式”方式更新计分账本，并更新记录状态。
    /// </summary>
    public bool TryApplyTextScoringResult(
        long answerRecordId,
        ScoreContribution contribution,
        string? feedback,
        DateTimeOffset nowUtc,
        [NotNullWhen(false)] out string? error)
    {
        error = null;
        Touch(nowUtc);

        if (!Answers.TryGetById(answerRecordId, out var record))
        {
            error = $"未找到 AnswerRecordId={answerRecordId}";
            return false;
        }

        Scores.Apply(answerRecordId, contribution, nowUtc);
        record.MarkScored(feedback);
        TextScoring.MarkCompleted(answerRecordId);

        return true;
    }

    /// <summary>
    ///     标记文本题评分失败（不抛异常，便于上层策略重试/降级）。
    /// </summary>
    public bool TryMarkTextScoringFailed(long answerRecordId, string? feedback, DateTimeOffset nowUtc)
    {
        Touch(nowUtc);

        if (!Answers.TryGetById(answerRecordId, out var record))
            return false;

        record.MarkFailed(feedback);
        TextScoring.MarkFailed(answerRecordId);
        return true;
    }
}

/// <summary>
///     答题历史：会话内的事实源（追加写）。
/// </summary>
public sealed class AnswerHistory
{
    private readonly Dictionary<string, long> _indexByQuestionId = new(StringComparer.Ordinal);
    private readonly List<AnswerRecord> _records = new(128);
    private long _nextId = 1;

    public int Count => _records.Count;

    public IReadOnlyList<AnswerRecord> Records => _records;

    public bool ContainsQuestionId(string questionId)
    {
        return _indexByQuestionId.ContainsKey(questionId);
    }

    public AnswerRecord Append(
        Question question,
        UserAnswer answer,
        DateTimeOffset presentedAtUtc,
        DateTimeOffset answeredAtUtc,
        long elapsedMs)
    {
        var id = _nextId++;
        var record = new AnswerRecord(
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

    public bool TryGetById(long answerRecordId, [NotNullWhen(true)] out AnswerRecord? record)
    {
        record = _records.FirstOrDefault(r => r.Id == answerRecordId);
        return record is not null;
    }
}

/// <summary>
///     单次作答事实记录（会话内实体）。
/// </summary>
public sealed class AnswerRecord
{
    internal AnswerRecord(
        long id,
        Question question,
        UserAnswer answer,
        DateTimeOffset presentedAtUtc,
        DateTimeOffset answeredAtUtc,
        long elapsedMs)
    {
        Id = id;
        Question = question;
        Answer = answer;
        PresentedAtUtc = presentedAtUtc;
        AnsweredAtUtc = answeredAtUtc;
        ElapsedMs = elapsedMs;
    }

    public long Id { get; }
    public Question Question { get; }
    public UserAnswer Answer { get; }
    public DateTimeOffset PresentedAtUtc { get; }
    public DateTimeOffset AnsweredAtUtc { get; }
    public long ElapsedMs { get; }

    public AnswerScoringStatus ScoringStatus { get; private set; } = AnswerScoringStatus.None;
    public string? Feedback { get; private set; }

    internal void MarkPendingLlm()
    {
        ScoringStatus = AnswerScoringStatus.PendingLlm;
    }

    internal void MarkScored(string? feedback)
    {
        ScoringStatus = AnswerScoringStatus.Scored;
        Feedback = feedback;
    }

    internal void MarkFailed(string? feedback)
    {
        ScoringStatus = AnswerScoringStatus.Failed;
        Feedback = feedback;
    }

    internal void MarkNotScored()
    {
        ScoringStatus = AnswerScoringStatus.None;
    }
}

public enum AnswerScoringStatus
{
    None = 0,
    PendingLlm = 1,
    Scored = 2,
    Failed = 3
}

/// <summary>
///     通用计分贡献（值对象）：本次答题对若干 scoreKey 的增量。
/// </summary>
public sealed record ScoreContribution(IReadOnlyDictionary<string, double> Deltas)
{
    public static ScoreContribution Empty { get; } = new(ImmutableDictionary<string, double>.Empty);

    public bool IsEmpty => Deltas.Count == 0;

    public static ScoreContribution FromChoiceAnswer(Question question, UserAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(answer);

        if (answer.IsEmpty) return Empty;

        var deltas = new Dictionary<string, double>(StringComparer.Ordinal);

        for (var i = 0; i < answer.Values.Length; i++)
        {
            var optionId = answer.Values[i];
            var option = question.GetOption(optionId);
            if (option?.Scores is null || option.Scores.Count == 0) continue;

            foreach (var (key, value) in option.Scores)
                if (deltas.TryGetValue(key, out var current))
                    deltas[key] = current + value;
                else
                    deltas[key] = value;
        }

        return deltas.Count == 0
            ? Empty
            : new ScoreContribution(new ReadOnlyDictionary<string, double>(deltas));
    }
}

/// <summary>
///     计分账本：维护会话的累计分数，并支持按 AnswerRecordId 幂等/替换式更新。
/// </summary>
public sealed class ScoreLedger
{
    private readonly Dictionary<long, ScoreContribution> _applied = new();
    private readonly Dictionary<QuestionType, int> _questionTypeCounts = new();
    private readonly Dictionary<string, double> _totals = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, double> Totals => _totals;
    public IReadOnlyDictionary<QuestionType, int> QuestionTypeCounts => _questionTypeCounts;
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    public void IncrementQuestionType(QuestionType type)
    {
        _questionTypeCounts.TryGetValue(type, out var count);
        _questionTypeCounts[type] = count + 1;
    }

    /// <summary>
    ///     应用某次作答的计分贡献。若该 AnswerRecordId 已存在旧贡献，将先回滚再应用新贡献。
    /// </summary>
    public void Apply(long answerRecordId, ScoreContribution contribution, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(contribution);

        if (_applied.TryGetValue(answerRecordId, out var existing))
            ApplyDelta(existing.Deltas, true);

        if (contribution.IsEmpty)
        {
            _applied.Remove(answerRecordId);
            UpdatedAtUtc = nowUtc;
            return;
        }

        ApplyDelta(contribution.Deltas, false);
        _applied[answerRecordId] = contribution;
        UpdatedAtUtc = nowUtc;
    }

    private void ApplyDelta(IReadOnlyDictionary<string, double> deltas, bool negate)
    {
        foreach (var (key, value) in deltas)
        {
            _totals.TryGetValue(key, out var current);
            _totals[key] = current + (negate ? -value : value);
        }
    }
}

/// <summary>
///     文本题评分跟踪器：记录待评分与进行中的 AnswerRecordId。
/// </summary>
public sealed class TextScoringTracker
{
    private readonly HashSet<long> _inFlight = new();
    private readonly Queue<long> _pending = new();

    public int PendingCount => _pending.Count;
    public int InFlightCount => _inFlight.Count;

    public void Enqueue(long answerRecordId)
    {
        if (answerRecordId <= 0)
            throw new ArgumentOutOfRangeException(nameof(answerRecordId), "answerRecordId 必须为正整数");

        if (_inFlight.Contains(answerRecordId))
            return;

        _pending.Enqueue(answerRecordId);
    }

    /// <summary>
    ///     取出一批待评分项，并标记为 InFlight（避免重复派发）。
    /// </summary>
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

    public void MarkCompleted(long answerRecordId)
    {
        _inFlight.Remove(answerRecordId);
    }

    public void MarkFailed(long answerRecordId)
    {
        _inFlight.Remove(answerRecordId);
    }
}

/// <summary>
///     建议跟踪器：按“每 N 题”产生 checkpoint，并保存最新/历史建议。
/// </summary>
public sealed class SuggestionTracker
{
    private readonly List<SessionSuggestion> _history = new(8);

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

    public SessionSuggestion? Latest { get; private set; }
    public IReadOnlyList<SessionSuggestion> History => _history;

    /// <summary>
    ///     是否存在待处理的建议请求（Requested > Completed）。
    /// </summary>
    public bool HasPendingRequest => LastRequestedCheckpoint > LastCompletedCheckpoint;

    public void ConfigureInterval(int intervalAnswers)
    {
        IntervalAnswers = intervalAnswers < 0 ? 0 : intervalAnswers;
    }

    /// <summary>
    ///     观察已答题数量变化，若满足触发条件则更新 LastRequestedCheckpoint。
    /// </summary>
    public void ObserveAnsweredCount(int answeredCount)
    {
        if (IntervalAnswers <= 0) return;
        if (answeredCount <= 0) return;
        if (answeredCount % IntervalAnswers != 0) return;
        if (answeredCount <= LastRequestedCheckpoint) return;

        LastRequestedCheckpoint = answeredCount;
    }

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

        // 乱序/过期保护：只接受更大的 checkpoint
        if (checkpoint <= LastCompletedCheckpoint)
        {
            error = $"建议已过期：checkpoint={checkpoint} <= LastCompletedCheckpoint={LastCompletedCheckpoint}";
            return false;
        }

        var suggestion = new SessionSuggestion(checkpoint, text, nowUtc);
        Latest = suggestion;
        _history.Add(suggestion);

        LastCompletedCheckpoint = checkpoint;
        return true;
    }
}

public readonly record struct SessionSuggestion(int Checkpoint, string Text, DateTimeOffset CreatedAtUtc);

/// <summary>
///     会话元数据：时间戳与审计字段。
/// </summary>
public sealed class SessionMetadata
{
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastActiveAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAtUtc { get; private set; }

    public long TotalElapsedSeconds => (long)(LastActiveAtUtc - CreatedAtUtc).TotalSeconds;

    public void Touch(DateTimeOffset nowUtc)
    {
        LastActiveAtUtc = nowUtc;
    }

    public void End(DateTimeOffset nowUtc)
    {
        EndedAtUtc = nowUtc;
        LastActiveAtUtc = nowUtc;
    }
}