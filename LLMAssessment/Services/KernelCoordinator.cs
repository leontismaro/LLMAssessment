using System.Diagnostics;
using LLMAssessment.Models.Dto;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;

namespace LLMAssessment.Services;

/// <summary>
///     Kernel 协调器实现。
///     <para>
///         实现了针对 OpenAI 协议族（包括 Azure, DeepSeek, Moonshot）的配置策略。
///     </para>
/// </summary>
public sealed class KernelCoordinator
{
    private readonly ILogger<KernelCoordinator> _logger;

    public KernelCoordinator(ILogger<KernelCoordinator> logger)
    {
        _logger = logger;
    }

    public async Task<LlmInvocationResult> InvokeWithPluginAsync(
        Kernel kernel,
        ChatHistory history,
        KernelPlugin plugin,
        CancellationToken ct = default)
    {
        // Fail Fast: 必须参数校验
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(plugin);

        // 1. 动态挂载插件 (Scoped Kernel 模式)
        if (!kernel.Plugins.Contains(plugin.Name)) kernel.Plugins.Add(plugin);

        var chatService = kernel.GetRequiredService<IChatCompletionService>();
        // 2. 构建执行配置
        var settings = CreateSettings(enableTools: true);
        var sw = Stopwatch.StartNew();

        try
        {
            // 3. 执行 LLM 请求 
            var result = await chatService.GetChatMessageContentAsync(
                history,
                settings,
                kernel,
                ct).ConfigureAwait(false);

            // 4. 解析意图
            // 检查 LLM 是否发出了工具调用请求
            var toolCalls = result.Items.OfType<FunctionCallContent>().ToList();

            // case A: 没调工具 -> 视为业务失败
            if (toolCalls.Count == 0)
            {
                sw.Stop();
                _logger.LogWarning("LLM 未捕获意图：期望调用工具。Length: {Len}", result.Content?.Length ?? 0);
                return LlmInvocationResult.Failure(result.Content ?? "Empty Response from LLM");
            }

            _logger.LogInformation("LLM 命中 {Count} 个工具调用。正在执行...", toolCalls.Count);

            foreach (var call in toolCalls)
                // 5. 执行工具逻辑
                await call.InvokeAsync(kernel, ct).ConfigureAwait(false);

            sw.Stop();

            // 6. 中断返回 (Interrupt)
            return LlmInvocationResult.Success(
                (int)sw.ElapsedMilliseconds,
                "Tool execution completed locally.",
                toolCalls.Count);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("LLM 请求被用户取消。");
            throw;
        }
        catch (Exception ex)
        {
            // 关键：上游/网络瞬时失败需要由更上层（Dispatcher）统一治理重试/退避，
            // 这里不应吞并异常并伪装成“语义失败”，否则上层无法区分 NoToolCall 与传输失败。
            _logger.LogError(ex, "LLM 交互异常: {Message}", ex.Message);
            throw;
        }
    }

    /// <summary>
    ///     纯文本模式调用（不启用工具）。
    /// </summary>
    public async Task<ChatMessageContent> InvokeWithoutPluginAsync(
        Kernel kernel,
        ChatHistory history,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(history);

        var chatService = kernel.GetRequiredService<IChatCompletionService>();
        var settings = CreateSettings(enableTools: false);

        try
        {
            return await chatService.GetChatMessageContentAsync(
                history,
                settings,
                kernel,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "纯文本模式调用失败。");
            throw;
        }
    }

    private static PromptExecutionSettings CreateSettings(bool enableTools)
    {
        if (!enableTools)
            return new OpenAIPromptExecutionSettings();

        return new OpenAIPromptExecutionSettings
        {
            ToolCallBehavior = ToolCallBehavior.EnableKernelFunctions
        };
    }
}
