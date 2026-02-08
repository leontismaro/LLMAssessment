using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.SessionPersistence;

namespace LLMAssessment.Core.Models.SessionRuntime;

/// <summary>
///     会话运行时上下文：聚合答题事实、计分、评分队列与建议状态。
/// </summary>
internal sealed class SessionContext
{
    /// <summary>
    ///     答题事实日志（题目+答案+时间）。
    /// </summary>
    internal AnswerLog AnswerLog { get; } = new();

    /// <summary>
    ///     计分账本（累计分值与题型计数）。
    /// </summary>
    internal ScoreLedger ScoreLedger { get; } = new();

    /// <summary>
    ///     文本题评分队列（待评分与进行中）。
    /// </summary>
    internal TextScoringQueue TextScoringQueue { get; } = new();

    /// <summary>
    ///     建议触发点追踪器（checkpoint 记录）。
    /// </summary>
    internal SuggestionCheckpointTracker SuggestionTracker { get; } = new();

    /// <summary>
    ///     会话元数据（时间戳与审计字段）。
    /// </summary>
    internal SessionMetadata Metadata { get; } = new();

    /// <summary>
    ///     当前展示给用户、等待提交答案的题目。
    /// </summary>
    public Question? CurrentQuestion { get; private set; }

    /// <summary>
    ///     当前题目展示时间（UTC）。
    /// </summary>
    public DateTimeOffset? CurrentPresentedAtUtc { get; private set; }

    /// <summary>
    ///     已展示题目序号（用于恢复后延续题号）。
    /// </summary>
    public int IssuedQuestionSequence { get; private set; }

    /// <summary>
    ///     已答题数量。
    /// </summary>
    public int AnsweredCount => AnswerLog.Count;

    /// <summary>
    ///     生成会话上下文快照（只读视图）。
    /// </summary>
    /// <param name="plan">会话静态清单</param>
    public ContextSnapshot CreateSnapshot(SessionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var answeredQuestions = AnswerLog.Records
            .Select(record => new AnsweredQuestionSnapshot(
                record.Question,
                record.Answer,
                record.AnsweredAtUtc.UtcDateTime))
            .ToList();

        var scores = new ReadOnlyDictionary<string, double>(
            new Dictionary<string, double>(ScoreLedger.Totals, StringComparer.Ordinal));

        var questionTypeCounts = new ReadOnlyDictionary<QuestionType, int>(
            new Dictionary<QuestionType, int>(ScoreLedger.QuestionTypeCounts));

        return new ContextSnapshot(
            plan,
            CurrentQuestion,
            CurrentPresentedAtUtc,
            answeredQuestions,
            scores,
            questionTypeCounts,
            Metadata.CreatedAtUtc,
            Metadata.LastActiveAtUtc,
            Metadata.EndedAtUtc,
            IssuedQuestionSequence);
    }

    /// <summary>
    ///     更新最后活跃时间。
    /// </summary>
    /// <param name="nowUtc">当前时间（UTC）</param>
    public void Touch(DateTimeOffset nowUtc)
    {
        Metadata.Touch(nowUtc);
    }

    /// <summary>
    ///     标记已向用户展示下一题，开始计时。
    /// </summary>
    /// <param name="question">当前题目</param>
    /// <param name="nowUtc">展示时间（UTC）</param>
    public void BeginQuestion(Question question, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(question);

        CurrentQuestion = question;
        CurrentPresentedAtUtc = nowUtc;
        IssuedQuestionSequence = Math.Max(IssuedQuestionSequence, TryParseQuestionSequence(question.Id));
        Touch(nowUtc);
    }

    /// <summary>
    ///     清空当前题目指针。
    /// </summary>
    public void ClearCurrentQuestion()
    {
        CurrentQuestion = null;
        CurrentPresentedAtUtc = null;
    }

    /// <summary>
    ///     提交答案：写入事实记录、同步选择题计分、文本题入队等待评分。
    /// </summary>
    /// <param name="answer">用户答案</param>
    /// <param name="nowUtc">提交时间（UTC）</param>
    /// <param name="answerRecordId">生成的答题记录 ID</param>
    public ValidationResult TrySubmitAnswer(UserAnswer answer, DateTimeOffset nowUtc, out long answerRecordId)
    {
        answerRecordId = 0;
        Touch(nowUtc);

        var currentQuestion = CurrentQuestion;
        var presentedAtUtc = CurrentPresentedAtUtc;

        if (currentQuestion is null || presentedAtUtc is null)
            return ValidationResult.Fail("当前没有待提交答案的题目（未展示题目或已被清空）");

        var validation = currentQuestion.ValidateAnswer(answer);
        if (!validation) return validation;

        if (AnswerLog.ContainsQuestionId(currentQuestion.Id))
            return ValidationResult.Fail($"题目 '{currentQuestion.Id}' 已作答，不能重复提交");

        var elapsedMs = (long)(nowUtc - presentedAtUtc.Value).TotalMilliseconds;
        if (elapsedMs < 0) elapsedMs = 0;

        var record = AnswerLog.Append(currentQuestion, answer, presentedAtUtc.Value, nowUtc, elapsedMs);
        answerRecordId = record.Id;

        ScoreLedger.IncrementQuestionType(currentQuestion.Type);

        if (answer.IsEmpty)
        {
            record.MarkNotScored();
        }
        else if (currentQuestion.IsChoiceType)
        {
            var delta = ScoreDelta.FromChoiceAnswer(currentQuestion, answer);
            if (delta.IsEmpty)
            {
                record.MarkNotScored();
            }
            else
            {
                ScoreLedger.Apply(record.Id, delta, nowUtc);
                record.MarkScored(null);
            }
        }
        else if (currentQuestion.IsTextType)
        {
            record.MarkPendingLlm();
            TextScoringQueue.Enqueue(record.Id);
        }
        else
        {
            record.MarkNotScored();
        }

        SuggestionTracker.ObserveAnsweredCount(AnswerLog.Count);

        ClearCurrentQuestion();
        return ValidationResult.Success();
    }

    /// <summary>
    ///     回写文本题评分结果：以替换式方式更新计分账本，并更新记录状态。
    /// </summary>
    /// <param name="answerRecordId">答题记录 ID</param>
    /// <param name="delta">计分增量</param>
    /// <param name="feedback">评分反馈</param>
    /// <param name="nowUtc">当前时间（UTC）</param>
    /// <param name="error">失败原因</param>
    public bool TryApplyTextScoringResult(
        long answerRecordId,
        ScoreDelta delta,
        string? feedback,
        DateTimeOffset nowUtc,
        [NotNullWhen(false)] out string? error)
    {
        error = null;
        Touch(nowUtc);

        if (!AnswerLog.TryGetById(answerRecordId, out var record))
        {
            error = $"未找到 AnswerRecordId={answerRecordId}";
            return false;
        }

        ScoreLedger.Apply(answerRecordId, delta, nowUtc);
        record.MarkScored(feedback);
        TextScoringQueue.MarkCompleted(answerRecordId);

        return true;
    }

    /// <summary>
    ///     标记文本题评分失败（不抛异常，便于上层策略重试/降级）。
    /// </summary>
    /// <param name="answerRecordId">答题记录 ID</param>
    /// <param name="feedback">失败原因或反馈</param>
    /// <param name="nowUtc">当前时间（UTC）</param>
    public bool TryMarkTextScoringFailed(long answerRecordId, string? feedback, DateTimeOffset nowUtc)
    {
        Touch(nowUtc);

        if (!AnswerLog.TryGetById(answerRecordId, out var record))
            return false;

        record.MarkFailed(feedback);
        TextScoringQueue.MarkFailed(answerRecordId);
        return true;
    }

    /// <summary>
    ///     从持久化快照恢复上下文状态。
    /// </summary>
    /// <param name="snapshot">会话快照</param>
    public void RestoreFromSnapshot(SessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var records = new List<AnswerLogEntry>(snapshot.Answers.Count);
        var applied = new Dictionary<long, ScoreDelta>();
        var totals = new Dictionary<string, double>(StringComparer.Ordinal);
        var questionTypeCounts = new Dictionary<QuestionType, int>();
        var pendingTextScoringIds = new List<long>();
        var maxSequence = 0;

        foreach (var answerSnapshot in snapshot.Answers.OrderBy(item => item.AnswerRecordId))
        {
            var record = new AnswerLogEntry(
                answerSnapshot.AnswerRecordId,
                answerSnapshot.Question,
                answerSnapshot.Answer,
                answerSnapshot.PresentedAtUtc,
                answerSnapshot.AnsweredAtUtc,
                answerSnapshot.ElapsedMs,
                answerSnapshot.ScoringStatus,
                answerSnapshot.Feedback);

            records.Add(record);

            questionTypeCounts.TryGetValue(answerSnapshot.Question.Type, out var count);
            questionTypeCounts[answerSnapshot.Question.Type] = count + 1;

            var currentSequence = TryParseQuestionSequence(answerSnapshot.Question.Id);
            if (currentSequence > maxSequence)
                maxSequence = currentSequence;

            if (answerSnapshot.ScoringStatus == AnswerScoringStatus.PendingLlm)
                pendingTextScoringIds.Add(answerSnapshot.AnswerRecordId);

            if (answerSnapshot.ScoreDelta is null || answerSnapshot.ScoreDelta.Count == 0)
                continue;

            var delta = new ScoreDelta(new ReadOnlyDictionary<string, double>(
                new Dictionary<string, double>(answerSnapshot.ScoreDelta, StringComparer.Ordinal)));
            applied[answerSnapshot.AnswerRecordId] = delta;

            foreach (var (key, value) in delta.Deltas)
            {
                totals.TryGetValue(key, out var existing);
                totals[key] = existing + value;
            }
        }

        AnswerLog.Load(records);
        ScoreLedger.Load(totals, questionTypeCounts, applied, snapshot.Metadata.LastActiveAtUtc);
        Metadata.Restore(snapshot.Metadata.CreatedAtUtc, snapshot.Metadata.LastActiveAtUtc,
            snapshot.Metadata.EndedAtUtc);

        CurrentQuestion = snapshot.CurrentQuestion;
        CurrentPresentedAtUtc = snapshot.CurrentPresentedAtUtc;

        var currentQuestionSequence = snapshot.CurrentQuestion is null
            ? 0
            : TryParseQuestionSequence(snapshot.CurrentQuestion.Id);

        IssuedQuestionSequence =
            Math.Max(snapshot.IssuedQuestionSequence, Math.Max(maxSequence, currentQuestionSequence));
        TextScoringQueue.Load(pendingTextScoringIds);
    }

    /// <summary>
    ///     手动设置已展示题目序号。
    /// </summary>
    /// <param name="sequence">序号</param>
    public void SetIssuedQuestionSequence(int sequence)
    {
        if (sequence < 0)
            throw new ArgumentOutOfRangeException(nameof(sequence), "序号不能为负数。");

        IssuedQuestionSequence = sequence;
    }

    private static int TryParseQuestionSequence(string questionId)
    {
        if (string.IsNullOrWhiteSpace(questionId))
            return 0;

        var marker = questionId.LastIndexOf("_q", StringComparison.Ordinal);
        if (marker < 0 || marker + 2 >= questionId.Length)
            return 0;

        var number = questionId[(marker + 2)..];
        return int.TryParse(number, out var sequence) && sequence > 0
            ? sequence
            : 0;
    }
}