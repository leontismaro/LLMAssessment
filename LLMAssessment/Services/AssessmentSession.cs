using System.Threading.Channels;
using LLMAssessment.Models;
using LLMAssessment.Models.Dto;
using LLMAssessment.Models.Enums;
using LLMAssessment.Models.SessionRuntime;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.Services;

/// <summary>
///     评估会话门面：协调上下文、题目生产与持久化。
/// </summary>
public sealed class AssessmentSession : IAsyncDisposable
{
    // 运行时上下文
    private readonly SessionContext _context = new();

    // 上下文锁
    private readonly object _contextLock = new();

    // 日志记录器
    private readonly ILogger<AssessmentSession> _logger;

    // 题目生产者
    private readonly QuestionProducer _producer;

    // 状态锁
    private readonly object _stateLock = new();

    // 释放标记
    private int _disposed;

    // 会话状态
    private volatile SessionState _status = SessionState.NotStarted;

    /// <summary>
    ///     构造评估会话实例。
    /// </summary>
    /// <param name="sessionPlan">会话清单</param>
    /// <param name="producer">题目生产者</param>
    /// <param name="logger">日志记录器</param>
    public AssessmentSession(
        SessionPlan sessionPlan,
        QuestionProducer producer,
        ILogger<AssessmentSession> logger)
    {
        ArgumentNullException.ThrowIfNull(sessionPlan);
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(logger);

        SessionId = sessionPlan.SessionId;
        Plan = sessionPlan;
        _logger = logger;
        _producer = producer;
    }

    /// <summary>会话唯一标识符</summary>
    public string SessionId { get; }

    /// <summary>会话静态数据</summary>
    public SessionPlan Plan { get; }

    /// <summary>当前会话状态</summary>
    public SessionState Status => _status;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CompleteAsync().ConfigureAwait(false);
        await _producer.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     启动会话。
    /// </summary>
    public void Start()
    {
        ThrowIfDisposed();

        lock (_stateLock)
        {
            if (_status != SessionState.NotStarted)
                throw new InvalidOperationException($"无法启动：当前状态为 {_status}，期望 {SessionState.NotStarted}");

            _status = SessionState.InProgress;
        }

        _producer.Start();
        _logger.LogInformation("会话已启动 SessionId={SessionId}", SessionId);
    }

    /// <summary>
    ///     暂停会话。
    /// </summary>
    public async ValueTask PauseAsync()
    {
        ThrowIfDisposed();

        lock (_stateLock)
        {
            if (_status != SessionState.InProgress)
                return;
            _status = SessionState.Suspended;
        }

        await _producer.PauseAsync().ConfigureAwait(false);
        _logger.LogInformation("会话已暂停 SessionId={SessionId}", SessionId);
        // await SaveAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     恢复会话。
    /// </summary>
    public void Resume()
    {
        ThrowIfDisposed();

        lock (_stateLock)
        {
            if (_status != SessionState.Suspended)
                return;
            _status = SessionState.InProgress;
        }

        _producer.Resume();
        _logger.LogInformation("会话已恢复 SessionId={SessionId}", SessionId);
    }

    /// <summary>
    ///     完成会话并关闭生产者。
    /// </summary>
    /// <param name="timeout">等待生产者退出的超时时间</param>
    public async Task CompleteAsync(TimeSpan? timeout = null)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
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
        // await SaveAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     获取下一题。
    /// </summary>
    public async ValueTask<Question> GetQuestionAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (_producer.TryRead(out var item))
        {
            lock (_contextLock)
            {
                _context.BeginQuestion(item, DateTimeOffset.UtcNow);
            }
            return item;
        }

        try
        {
            var next = await _producer.ReadAsync(ct).ConfigureAwait(false);
            lock (_contextLock)
            {
                _context.BeginQuestion(next, DateTimeOffset.UtcNow);
            }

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

        // await SaveAsync(ct).ConfigureAwait(false);
    }

    internal ContextSnapshot GetSnapshotSafe()
    {
        lock (_contextLock)
        {
            return _context.CreateSnapshot(Plan);
        }
    }

    internal (int QueueStock, int QueueCapacity, int PendingEnqueueStock) GetPipelineInventory()
    {
        return (_producer.QueueStock, _producer.QueueCapacity, _producer.PendingEnqueueStock);
    }

    internal void HandleProducerFault(Exception ex)
    {
        lock (_stateLock)
        {
            _status = SessionState.Faulted;
        }
        _logger.LogError(ex, "会话生产者故障 SessionId={SessionId}", SessionId);
    }

    /*
    
    /// <summary>
    ///     保存会话状态（若配置了持久化）。
    /// </summary>
    public Task SaveAsync(CancellationToken ct)
    {
        if (_persistence is null)
            return Task.CompletedTask;

        var state = BuildStateDto(DateTimeOffset.UtcNow);
        return _persistence.SaveAsync(state, ct);
    }

    internal void HandleProducerFault(Exception ex)
    {
        lock (_stateLock)
        {
            _status = SessionState.Faulted;
        }

        _logger.LogError(ex, "会话生产者故障 SessionId={SessionId}", SessionId);
    }

    private SessionStateDto BuildStateDto(DateTimeOffset nowUtc)
    {
        ContextSnapshot snapshot;
        lock (_contextLock)
        {
            snapshot = _context.CreateSnapshot(Plan);
        }

        return new SessionStateDto(Plan, _status, snapshot, nowUtc);
    }

    */
    
    
    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 1) return;
        throw new ObjectDisposedException(nameof(AssessmentSession));
    }
}
