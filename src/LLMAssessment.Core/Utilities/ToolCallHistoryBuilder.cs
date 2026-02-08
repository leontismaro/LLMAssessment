using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Core.Utilities;

/// <summary>
///     聊天历史构建工具。
///     <para>
///         负责构建伪造的 Function Calling 对话历史，用于 Context Injection（上下文注入）模式。
///         通过模拟 "Assistant 请求 -> Tool 返回" 的历史，引导模型基于既定数据生成内容。
///     </para>
/// </summary>
public static class ToolCallHistoryBuilder
{
    private const string DefaultPluginName = "quiz_session";

    // 缓存 JSON 选项以避免重复分配
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    ///     向 ChatHistory 追加一对工具调用消息（Assistant FunctionCall + Tool FunctionResult）。
    /// </summary>
    /// <param name="history">目标 ChatHistory</param>
    /// <param name="functionName">工具函数名称</param>
    /// <param name="resultData">工具返回的结果数据（将被序列化为 JSON）</param>
    /// <param name="pluginName">插件名称（可选，默认为 "quiz_session"）</param>
    /// <param name="callId">调用 ID（可选，默认自动生成）</param>
    /// <exception cref="ArgumentNullException">当 history 为 null 时抛出</exception>
    public static void AppendToolPair(
        ChatHistory history,
        string functionName,
        object resultData,
        string? pluginName = null,
        string? callId = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (string.IsNullOrWhiteSpace(functionName))
            throw new ArgumentException("函数名称(functionName)不能为空。", nameof(functionName));

        var actualPluginName = pluginName ?? DefaultPluginName;
        var actualCallId = callId ?? $"call_{Guid.NewGuid():N}";

        // 1. 序列化数据 (Fast Path)
        var resultText = resultData is string strData
            ? strData
            : JsonSerializer.Serialize(resultData, JsonOptions);

        // 2. 构建 Assistant 消息 (模拟发起调用)
        var assistantMessage = new ChatMessageContent(
            AuthorRole.Assistant,
            content: null
        );
        assistantMessage.Items.Add(new FunctionCallContent(
            functionName,
            actualPluginName,
            actualCallId,
            new KernelArguments()
        ));

        // 3. 构建 Tool 消息 (模拟收到结果)
        var toolMessage = new ChatMessageContent(
            AuthorRole.Tool,
            content: null
        );
        toolMessage.Items.Add(new FunctionResultContent(
            functionName,
            actualPluginName,
            actualCallId,
            resultText
        ));

        // 4. 原子性追加
        history.Add(assistantMessage);
        history.Add(toolMessage);
    }

    /// <summary>
    ///     批量追加多个工具调用对（性能优化版）。
    ///     适用于需要注入大量上下文的场景（如 RAG 检索结果）。
    /// </summary>
    /// <param name="history">目标 ChatHistory</param>
    /// <param name="toolCalls">工具调用元组列表 (functionName, resultData)</param>
    /// <param name="pluginName">统一插件名称</param>
    public static void AppendToolPairBatch(
        ChatHistory history,
        IEnumerable<(string FunctionName, object ResultData)> toolCalls,
        string? pluginName = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(toolCalls);

        foreach (var (functionName, resultData) in toolCalls)
            AppendToolPair(history, functionName, resultData, pluginName);
    }
}