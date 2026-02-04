using System.Threading.Channels;
using LLMAssessment.Abstractions;
using LLMAssessment.Models;
using LLMAssessment.Models.Configuration;
using LLMAssessment.Models.SessionRuntime;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.Services;

/// <summary>
///     题目生产者：负责从题目源拉取题目并写入 Channel。
/// </summary>
public sealed class QuestionProducer : IAsyncDisposable
{
    // 题目输出通道
    private readonly Channel<Question> _channel;

    // 生命周期取消源
    private readonly CancellationTokenSource _lifecycleCts = new();

    // 日志记录器
    private readonly ILogger<QuestionProducer> _logger;

    // 故障回调
    private readonly Action<Exception> _onFault;

    // 会话配置
    private readonly SessionOptions _options;

    // 暂停闸门
    private readonly SemaphoreSlim _pauseGate = new(1, 1);

    // 会话上下文快照提供者（只读视图）
    private readonly Func<ContextSnapshot> _snapshotProvider;

    // 题目源
    private readonly IQuestionSource _source;

    // 释放标记
    private int _disposed;

    // 启动标记
    private int _started;

    // 生产者任务
    private Task? _workerTask;

    // 题目序号（用于生成稳定递增 Id）
    private int _questionSequence;

    /// <summary>
    ///     构造题目生产者。
    /// </summary>
    /// <param name="source">题目源</param>
    /// <param name="options">会话配置</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="onFault">故障回调</param>
    /// <param name="snapshotProvider">会话快照提供者</param>
    public QuestionProducer(
        IQuestionSource source,
        SessionOptions options,
        ILogger<QuestionProducer> logger,
        Action<Exception> onFault,
        Func<ContextSnapshot> snapshotProvider)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(onFault);
        ArgumentNullException.ThrowIfNull(snapshotProvider);

        _source = source;
        _options = options;
        _logger = logger;
        _onFault = onFault;
        _snapshotProvider = snapshotProvider;

        _channel = Channel.CreateBounded<Question>(new BoundedChannelOptions(_options.QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = true
        });
    }

    /// <summary>
    ///     题目读取器。
    /// </summary>
    public ChannelReader<Question> Reader => _channel.Reader;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CompleteAsync().ConfigureAwait(false);
        _lifecycleCts.Dispose();
        _pauseGate.Dispose();
    }

    /// <summary>
    ///     启动生产者任务。
    /// </summary>
    public void Start()
    {
        ThrowIfDisposed();

        if (Interlocked.Exchange(ref _started, 1) == 1)
            throw new InvalidOperationException("题目生产者已启动，不能重复启动。");

        _workerTask = Task.Run(WorkerLoopAsync);
    }

    /// <summary>
    ///     暂停生产者（批次边界生效）。
    /// </summary>
    public async ValueTask PauseAsync()
    {
        ThrowIfDisposed();

        if (_pauseGate.CurrentCount == 0)
            return;

        await _pauseGate.WaitAsync().ConfigureAwait(false);
        _logger.LogInformation("题目生产者已暂停。");
    }

    /// <summary>
    ///     恢复生产者。
    /// </summary>
    public void Resume()
    {
        ThrowIfDisposed();

        if (_pauseGate.CurrentCount == 0)
            _pauseGate.Release();

        _logger.LogInformation("题目生产者已恢复。");
    }

    /// <summary>
    ///     完成生产者：取消后台任务并关闭 Channel。
    /// </summary>
    /// <param name="timeout">等待生产者退出的超时时间</param>
    public async Task CompleteAsync(TimeSpan? timeout = null)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        var taskToWait = _workerTask;

        if (_pauseGate.CurrentCount == 0)
            try
            {
                _pauseGate.Release();
            }
            catch (SemaphoreFullException)
            {
                // 竞态下可能已被释放
            }

        await _lifecycleCts.CancelAsync().ConfigureAwait(false);

        if (taskToWait is not null)
        {
            var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(5);
            try
            {
                await taskToWait.WaitAsync(effectiveTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _logger.LogWarning("题目生产者未在 {Timeout} 内退出。", effectiveTimeout);
            }
            catch (OperationCanceledException)
            {
                // 预期行为
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "题目生产者异常退出。");
            }
        }

        _channel.Writer.TryComplete();
    }

    /// <summary>
    ///     后台生产者循环：从上游批量拉取题目，写入 Channel；支持暂停、取消、背压、失败重试与退避。
    /// </summary>
    private async Task WorkerLoopAsync()
    {
        var failures = 0;
        var token = _lifecycleCts.Token;

        try
        {
            // 主循环
            while (!token.IsCancellationRequested)
            {
                // 等到 Channel “有空间可写”
                if (!await _channel.Writer.WaitToWriteAsync(token).ConfigureAwait(false))
                    break; 

                await _pauseGate.WaitAsync(token).ConfigureAwait(false);
                _pauseGate.Release();

                try
                {
                    // 3) 获取快照
                    var snapshot = _snapshotProvider();
                    // 4) 从上游批量拉题
                    // usePlugin 决定是否启用工具插件（true=工具调用，false=纯文本 JSON）
                    var batch = await _source.FetchBatchAsync(
                            _options.BatchSize,
                            snapshot,
                            _options.UsePlugin,
                            token)
                        .ConfigureAwait(false);

                    EnsureQuestionSequence(snapshot);
                    batch = AssignQuestionIds(batch, snapshot.Plan.SessionId);

                    // 5) 拉成功，连续失败次数清零
                    failures = 0;

                    // 6) 写入 Channel（逐条写；也可以按需改成批量写策略）
                    foreach (var question in batch)
                        await _channel.Writer.WriteAsync(question, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // 取消：向外抛，交给外层统一处理
                    throw;
                }
                catch (Exception ex)
                {
                    // 7) 拉题或写题失败：记录失败次数，达到上限就故障退出
                    failures++;
                    if (failures >= _options.ProducerMaxRetries)
                        throw new InvalidOperationException(
                            $"生产者连续失败 {failures} 次，已达上限", ex);

                    // 8) 指数退避重试
                    await ApplyExponentialBackoffAsync(failures, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // 正常关闭：属于预期
        }
        catch (Exception ex)
        {
            // 非取消类故障：通知回调 + 关闭 Channel（带异常）
            try
            {
                _onFault(ex);
            }
            catch (Exception callbackEx)
            {
                _logger.LogError(callbackEx, "题目生产者故障回调执行失败。");
            }

            _channel.Writer.TryComplete(ex);
            _logger.LogError(ex, "题目生产者故障退出。");
            return;
        }

        // 正常结束：完成 Channel，通知消费者“不会再有数据”
        _channel.Writer.TryComplete();
    }

    /// <summary>
    ///     应用指数退避延迟策略。
    /// </summary>
    /// <param name="attempt">当前尝试次数（1-based）</param>
    /// <param name="ct">取消令牌</param>
    private static async Task ApplyExponentialBackoffAsync(int attempt, CancellationToken ct)
    {
        var delayMs = 100 * (1 << Math.Min(attempt, 5));
        await Task.Delay(delayMs, ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     校准题目序号，确保与已答题数量对齐。
    /// </summary>
    /// <param name="snapshot">会话快照</param>
    private void EnsureQuestionSequence(ContextSnapshot snapshot)
    {
        if (_questionSequence >= snapshot.AnsweredQuestions.Count)
            return;

        _questionSequence = snapshot.AnsweredQuestions.Count;
    }

    /// <summary>
    ///     覆盖模型生成的题目 Id，改为会话内递增编号。
    /// </summary>
    /// <param name="batch">批量题目</param>
    /// <param name="sessionId">会话标识</param>
    /// <returns>替换后的题目列表</returns>
    private List<Question> AssignQuestionIds(List<Question> batch, string sessionId)
    {
        var updated = new List<Question>(batch.Count);
        foreach (var question in batch)
        {
            var id = $"{sessionId}_q{++_questionSequence:D3}";
            updated.Add(question with { Id = id });
        }

        return updated;
    }

    /// <summary>
    ///     释放检查：若已释放则抛异常。
    /// </summary>
    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 1) return;
        throw new ObjectDisposedException(nameof(QuestionProducer));
    }
}
