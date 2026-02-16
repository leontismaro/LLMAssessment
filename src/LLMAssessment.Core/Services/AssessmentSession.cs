using System.Threading.Channels;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.SessionPersistence;
using LLMAssessment.Core.Models.SessionRuntime;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;

namespace LLMAssessment.Core.Services;

/// <summary>
///     评估会话门面：协调上下文、题目生产与持久化。
/// </summary>
public sealed class AssessmentSession : IAsyncDisposable
{
    private const int SnapshotSchemaVersion = 1;

    // 运行时上下文
    private readonly SessionContext _context;

    // 上下文锁
    private readonly object _contextLock = new();

    // 日志记录器
    private readonly ILogger<AssessmentSession> _logger;

    // 会话配置
    private readonly SessionOptions _options;

    // 题目生产者
    private readonly QuestionProducer _producer;

    // 会话存储（可选）
    private readonly ISessionStore? _sessionStore;

    // 状态锁
    private readonly object _stateLock = new();

    // 完成标记
    private int _completed;

    // 释放标记
    private int _disposed;

    // 会话状态
    private volatile SessionState _status = SessionState.NotStarted;

    /// <summary>
    ///     构造评估会话实例。
    /// </summary>
    /// <param name="sessionPlan">会话清单</param>
    /// <param name="sessionOptions">会话配置</param>
    /// <param name="producer">题目生产者</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="sessionStore">会话持久化存储（可选）</param>
    public AssessmentSession(
        SessionPlan sessionPlan,
        SessionOptions sessionOptions,
        QuestionProducer producer,
        ILogger<AssessmentSession> logger,
        ISessionStore? sessionStore = null)
        : this(
            sessionPlan,
            sessionOptions,
            producer,
            logger,
            sessionStore,
            null)
    {
    }

    /// <summary>
    ///     供内部恢复/测试场景使用的构造函数。
    /// </summary>
    /// <param name="sessionPlan">会话清单</param>
    /// <param name="sessionOptions">会话配置</param>
    /// <param name="producer">题目生产者</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="sessionStore">会话持久化存储（可选）</param>
    /// <param name="sessionContext">已有运行时上下文（用于恢复）</param>
    /// <param name="initialStatus">恢复时的初始状态</param>
    internal AssessmentSession(
        SessionPlan sessionPlan,
        SessionOptions sessionOptions,
        QuestionProducer producer,
        ILogger<AssessmentSession> logger,
        ISessionStore? sessionStore,
        SessionContext? sessionContext = null,
        SessionState initialStatus = SessionState.NotStarted)
    {
        ArgumentNullException.ThrowIfNull(sessionPlan);
        ArgumentNullException.ThrowIfNull(sessionOptions);
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(logger);

        SessionId = sessionPlan.SessionId;
        Plan = sessionPlan;
        _options = sessionOptions;
        _logger = logger;
        _producer = producer;
        _sessionStore = sessionStore;
        _context = sessionContext ?? new SessionContext();
        _status = initialStatus;
    }

    /// <summary>会话唯一标识符</summary>
    public string SessionId { get; }

    /// <summary>会话静态数据</summary>
    public SessionPlan Plan { get; }

    /// <summary>当前会话状态</summary>
    public SessionState Status => _status;

    /// <summary>
    ///     获取当前会话运行态（当前题目与已答题数）。
    /// </summary>
    public SessionRuntimeState GetRuntimeState()
    {
        lock (_contextLock)
        {
            return new SessionRuntimeState(_context.CurrentQuestion, _context.AnsweredCount);
        }
    }

    /// <summary>
    ///     释放会话资源：先尝试完成会话，再释放生产者。
    /// </summary>
    /// <remarks>
    ///     多次调用是安全的。
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        if (Volatile.Read(ref _disposed) == 1)
            return;

        await CompleteAsync().ConfigureAwait(false);

        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        await _producer.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     启动会话并拉起题目生产管道。
    /// </summary>
    /// <exception cref="InvalidOperationException">当前状态不是 <see cref="SessionState.NotStarted" /> 时抛出。</exception>
    public void Start()
    {
        ThrowIfDisposed();

        lock (_stateLock)
        {
            if (_status != SessionState.NotStarted)
                throw new InvalidOperationException($"无法启动：当前状态为 {_status}，期望 {SessionState.NotStarted}");

            _status = SessionState.InProgress;
        }

        if (!_producer.IsStarted)
            _producer.Start();

        _logger.LogInformation("会话已启动 SessionId={SessionId}", SessionId);
    }

    /// <summary>
    ///     暂停会话并持久化当前快照。
    /// </summary>
    /// <remarks>
    ///     仅当状态为 <see cref="SessionState.InProgress" /> 时生效。
    /// </remarks>
    public async ValueTask PauseAsync()
    {
        ThrowIfDisposed();

        lock (_stateLock)
        {
            if (_status != SessionState.InProgress)
                return;
            _status = SessionState.Suspended;
        }

        if (_producer.IsStarted)
            await _producer.PauseAsync().ConfigureAwait(false);

        _logger.LogInformation("会话已暂停 SessionId={SessionId}", SessionId);
        await SaveAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     恢复会话。
    /// </summary>
    /// <remarks>
    ///     恢复后若生产者尚未启动则先启动；否则仅释放暂停闸门。
    /// </remarks>
    public void Resume()
    {
        ThrowIfDisposed();

        lock (_stateLock)
        {
            if (_status != SessionState.Suspended)
                return;
            _status = SessionState.InProgress;
        }

        // 恢复后的会话第一次 Resume 需要启动生产者；
        // 运行中暂停后的 Resume 则仅释放暂停闸门。
        if (_producer.IsStarted)
            _producer.Resume();
        else
            _producer.Start();

        _logger.LogInformation("会话已恢复 SessionId={SessionId}", SessionId);
    }

    /// <summary>
    ///     完成会话并关闭生产者，最终保存一次快照。
    /// </summary>
    /// <param name="timeout">等待生产者退出的超时时间</param>
    public async Task CompleteAsync(TimeSpan? timeout = null)
    {
        ThrowIfDisposed();

        if (Interlocked.Exchange(ref _completed, 1) == 1)
            return;

        lock (_stateLock)
        {
            if (_status is SessionState.Completed or SessionState.Faulted)
                return;

            _status = SessionState.Completed;
        }

        lock (_contextLock)
        {
            _context.Metadata.End(DateTimeOffset.UtcNow);
        }

        await _producer.CompleteAsync(timeout).ConfigureAwait(false);
        await SaveAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     获取下一题并登记为当前题目。
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>下一道可作答题目</returns>
    /// <exception cref="InvalidOperationException">题目队列关闭时抛出。</exception>
    public async ValueTask<Question> GetQuestionAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (_producer.TryRead(out var item))
        {
            lock (_contextLock)
            {
                _context.BeginQuestion(item, DateTimeOffset.UtcNow);
            }

            await SaveAsync(CancellationToken.None).ConfigureAwait(false);
            return item;
        }

        try
        {
            var next = await _producer.ReadAsync(ct).ConfigureAwait(false);
            lock (_contextLock)
            {
                _context.BeginQuestion(next, DateTimeOffset.UtcNow);
            }

            await SaveAsync(CancellationToken.None).ConfigureAwait(false);
            return next;
        }
        catch (ChannelClosedException ex)
        {
            throw new InvalidOperationException("题目队列已关闭。", ex);
        }
    }

    /// <summary>
    ///     提交答案并触发持久化。
    /// </summary>
    /// <param name="answer">用户答案</param>
    /// <param name="ct">取消令牌（当前实现仅用于签名一致性）</param>
    /// <exception cref="InvalidOperationException">答案不合法时抛出。</exception>
    public async Task SubmitAnswerAsync(UserAnswer answer, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        ValidationResult result;
        lock (_contextLock)
        {
            result = _context.TrySubmitAnswer(answer, DateTimeOffset.UtcNow, out _);
        }

        if (!result.IsValid)
            throw new InvalidOperationException(result.FirstError ?? "答案提交失败。");

        await SaveAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     处理一批待评分文本题：拉取队列 -> 调用评分器 -> 回写结果 -> 持久化。
    /// </summary>
    /// <param name="scorer">文本题评分器</param>
    /// <param name="maxBatchSize">单批最大处理量</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>本次尝试处理的条数</returns>
    public async Task<int> ScorePendingTextAnswersAsync(
        ITextAnswerScorer scorer,
        int maxBatchSize = 4,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(scorer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBatchSize);

        ContextSnapshot snapshot;
        List<TextScoringWorkItem> workItems;

        lock (_contextLock)
        {
            workItems = TakeTextScoringWorkItemsUnsafe(maxBatchSize);
            if (workItems.Count == 0)
                return 0;

            snapshot = _context.CreateSnapshot(Plan);
        }

        IReadOnlyList<TextScoringResult> results;
        try
        {
            results = await scorer.ScoreBatchAsync(snapshot, workItems, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var nowUtc = DateTimeOffset.UtcNow;
            lock (_contextLock)
            {
                foreach (var workItem in workItems)
                    _context.TryMarkTextScoringFailed(workItem.AnswerRecordId, $"评分异常：{ex.Message}", nowUtc);
            }

            await SaveAsync(CancellationToken.None).ConfigureAwait(false);
            _logger.LogWarning(ex, "文本题评分批次失败 SessionId={SessionId}", SessionId);
            return workItems.Count;
        }

        var now = DateTimeOffset.UtcNow;
        var resultMap = results
            .Where(result => result.AnswerRecordId > 0)
            .GroupBy(result => result.AnswerRecordId)
            .ToDictionary(group => group.Key, group => group.Last());

        lock (_contextLock)
        {
            foreach (var workItem in workItems)
            {
                if (!resultMap.TryGetValue(workItem.AnswerRecordId, out var result))
                {
                    _context.TryMarkTextScoringFailed(workItem.AnswerRecordId, "评分结果缺失。", now);
                    continue;
                }

                if (!result.IsSuccessful)
                {
                    _context.TryMarkTextScoringFailed(
                        workItem.AnswerRecordId,
                        result.ErrorMessage ?? result.Feedback ?? "评分失败。",
                        now);
                    continue;
                }

                var normalizedDelta = NormalizeScoreDelta(result.ScoreDelta);
                if (normalizedDelta.Count == 0)
                {
                    _context.TryMarkTextScoringFailed(workItem.AnswerRecordId, "评分结果未包含有效增量。", now);
                    continue;
                }

                var delta = new ScoreDelta(new ReadOnlyDictionary<string, double>(normalizedDelta));
                if (!_context.TryApplyTextScoringResult(workItem.AnswerRecordId, delta, result.Feedback, now, out _))
                    _context.TryMarkTextScoringFailed(workItem.AnswerRecordId, "写入评分结果失败。", now);
            }
        }

        await SaveAsync(CancellationToken.None).ConfigureAwait(false);
        return workItems.Count;
    }

    /// <summary>
    ///     保存会话状态（若配置了持久化）。
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public async Task SaveAsync(CancellationToken ct = default)
    {
        if (_sessionStore is null)
            return;

        var snapshot = BuildSnapshot(DateTimeOffset.UtcNow);
        await _sessionStore.SaveAsync(snapshot, ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     在线程安全前提下获取当前上下文快照。
    /// </summary>
    /// <returns>可供生产者读取的上下文快照</returns>
    internal ContextSnapshot GetSnapshotSafe()
    {
        lock (_contextLock)
        {
            return _context.CreateSnapshot(Plan);
        }
    }

    /// <summary>
    ///     获取当前生产管道库存信息（用于诊断日志）。
    /// </summary>
    /// <returns>
    ///     队列库存、队列容量、待入队数量。
    /// </returns>
    public (int QueueStock, int QueueCapacity, int PendingEnqueueStock) GetPipelineInventory()
    {
        return (_producer.QueueStock, _producer.QueueCapacity, _producer.PendingEnqueueStock);
    }

    /// <summary>
    ///     处理生产者故障：切换状态、记录日志并尽力保存现场。
    /// </summary>
    /// <param name="ex">生产者抛出的异常</param>
    internal void HandleProducerFault(Exception ex)
    {
        lock (_stateLock)
        {
            _status = SessionState.Faulted;
        }

        _logger.LogError(ex, "会话生产者故障 SessionId={SessionId}", SessionId);
        _ = SaveBestEffortAsync(CancellationToken.None);
    }

    /// <summary>
    ///     构建当前会话快照，用于持久化落盘。
    /// </summary>
    /// <param name="nowUtc">快照时间（UTC）</param>
    /// <returns>会话快照对象</returns>
    private SessionSnapshot BuildSnapshot(DateTimeOffset nowUtc)
    {
        SessionState status;
        lock (_stateLock)
        {
            status = _status;
        }

        SessionMetadataSnapshot metadata;
        Question? currentQuestion;
        DateTimeOffset? currentPresentedAtUtc;
        int issuedQuestionSequence;
        List<SessionAnswerSnapshot> answers;

        lock (_contextLock)
        {
            metadata = new SessionMetadataSnapshot(
                _context.Metadata.CreatedAtUtc,
                _context.Metadata.LastActiveAtUtc,
                _context.Metadata.EndedAtUtc);

            currentQuestion = _context.CurrentQuestion;
            currentPresentedAtUtc = _context.CurrentPresentedAtUtc;
            issuedQuestionSequence = _context.IssuedQuestionSequence;
            answers = BuildAnswerSnapshotsUnsafe();
        }

        return new SessionSnapshot(
            SnapshotSchemaVersion,
            SessionId,
            status,
            Plan,
            _options,
            metadata,
            currentQuestion,
            currentPresentedAtUtc,
            issuedQuestionSequence,
            answers,
            nowUtc);
    }

    /// <summary>
    ///     基于当前上下文构建答案快照列表。
    /// </summary>
    /// <returns>可持久化的答案快照集合</returns>
    private List<SessionAnswerSnapshot> BuildAnswerSnapshotsUnsafe()
    {
        var result = new List<SessionAnswerSnapshot>(_context.AnswerLog.Count);

        foreach (var record in _context.AnswerLog.Records)
        {
            IReadOnlyDictionary<string, double>? scoreDelta = null;
            if (_context.ScoreLedger.TryGetAppliedDelta(record.Id, out var delta) &&
                delta is not null &&
                !delta.IsEmpty)
                scoreDelta = new Dictionary<string, double>(delta.Deltas, StringComparer.Ordinal);

            result.Add(new SessionAnswerSnapshot(
                record.Id,
                record.Question,
                record.Answer,
                record.PresentedAtUtc,
                record.AnsweredAtUtc,
                record.ElapsedMs,
                record.ScoringStatus,
                record.Feedback,
                scoreDelta));
        }

        return result;
    }

    private List<TextScoringWorkItem> TakeTextScoringWorkItemsUnsafe(int maxBatchSize)
    {
        var ids = _context.TextScoringQueue.TakeBatch(maxBatchSize);
        if (ids.Count == 0)
            return [];

        var workItems = new List<TextScoringWorkItem>(ids.Count);
        var nowUtc = DateTimeOffset.UtcNow;

        foreach (var answerRecordId in ids)
        {
            if (!_context.AnswerLog.TryGetById(answerRecordId, out var record) || record is null)
            {
                _context.TryMarkTextScoringFailed(answerRecordId, "评分记录不存在。", nowUtc);
                continue;
            }

            workItems.Add(new TextScoringWorkItem(
                record.Id,
                record.Question,
                record.Answer,
                record.AnsweredAtUtc,
                record.ElapsedMs));
        }

        return workItems;
    }

    private static Dictionary<string, double> NormalizeScoreDelta(Dictionary<string, double>? scoreDelta)
    {
        if (scoreDelta is null || scoreDelta.Count == 0)
            return new Dictionary<string, double>(StringComparer.Ordinal);

        var normalized = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (rawKey, value) in scoreDelta)
        {
            var key = rawKey?.Trim();
            if (string.IsNullOrWhiteSpace(key))
                continue;

            if (double.IsNaN(value) || double.IsInfinity(value))
                continue;

            normalized[key] = value;
        }

        return normalized;
    }

    /// <summary>
    ///     最佳努力保存：保存失败只记录日志，不再向上抛出。
    /// </summary>
    /// <param name="ct">取消令牌</param>
    private async Task SaveBestEffortAsync(CancellationToken ct)
    {
        try
        {
            await SaveAsync(ct).ConfigureAwait(false);
        }
        catch (Exception saveEx)
        {
            _logger.LogError(saveEx, "会话故障后保存快照失败 SessionId={SessionId}", SessionId);
        }
    }

    /// <summary>
    ///     若会话已释放则抛出异常。
    /// </summary>
    /// <exception cref="ObjectDisposedException">会话已完成并释放。</exception>
    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 1) return;
        throw new ObjectDisposedException(nameof(AssessmentSession));
    }
}
