using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using LLMAssessment.Abstractions;
using LLMAssessment.Models;
using LLMAssessment.Models.Enums;
using LLMAssessment.Models.SessionRuntime;
using LLMAssessment.Utilities;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Services;

/// <summary>
///     出题对话历史构建器实现：将 <see cref="ContextSnapshot" /> 投影为轻量上下文并注入到 ChatHistory。
/// </summary>
public sealed class QuestionChatHistoryBuilder : IQuestionChatHistoryBuilder
{
    // recent_history 仅注入最近 N 条已答记录：
    // 1) 避免上下文爆炸（AnsweredQuestions 可能很长且每题包含 options）
    // 2) 出题“避免重复/适配用户”主要依赖最近行为，而不是全量历史
    private const int RecentHistoryMaxItems = 20;

    // 文本裁剪：控制注入体积，避免把长题干/长回答直接塞进上下文
    private const int MaxQuestionTextLength = 320;
    private const int MaxUserAnswerTextLength = 320;
    private const int MaxProfileTextLength = 600;

    // Tool 模式下注入快照使用的“伪造工具调用”标识（不要求真实存在的插件函数，仅用于上下文注入）
    private const string ContextToolPluginName = "quiz_session";
    private const string ContextToolFunctionName = "context_snapshot";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IGuardPromptProvider? _guardPromptProvider;

    public QuestionChatHistoryBuilder(IGuardPromptProvider? guardPromptProvider = null)
    {
        _guardPromptProvider = guardPromptProvider;
    }

    public ChatHistory Build(
        string systemPrompt,
        ContextSnapshot snapshot,
        int batchSize,
        bool usePlugin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemPrompt);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        // ChatHistory 结构（按顺序）：
        // 1) System: Guard（可选）
        // 2) System: systemPrompt（模板渲染结果）
        // 3) Tool 模式：注入 tool pair（FunctionCall + ToolResult） + 追加一条 User 指令
        //    文本模式：追加一条 User 指令（含 context_snapshot JSON，要求严格 JSON 输出）
        var history = new ChatHistory();

        var guard = GetGuardPrompt(usePlugin);
        if (!string.IsNullOrWhiteSpace(guard))
            history.AddSystemMessage(guard);

        history.AddSystemMessage(systemPrompt);

        // - assessment/config/profile：静态信息与用户偏好
        // - progress：全量统计（answered_count/scores/question_type_counts）
        // - recent_history：裁剪后的最近已答记录（q_text/user_ans），用于“避免重复/动态适配”
        var payload = BuildContextPayload(snapshot);

        if (usePlugin)
        {
            // Tool 模式：用 ToolCallHistoryBuilder 注入“伪造工具结果”
            ToolCallHistoryBuilder.AppendToolPair(
                history,
                ContextToolFunctionName,
                payload,
                pluginName: ContextToolPluginName);

            // 追加一条简短的回执
            history.AddAssistantMessage("已接收上下文与约束，我将严格遵循指令生成本批次题目，并通过 submit_questions 提交结果。");

            // 再追加一条短的 user 指令
            history.AddUserMessage(BuildToolModeUserInstruction(batchSize));
            return history;
        }

        // 文本模式：将快照 JSON 放在同一条 user message 中（guard/systemPrompt 之后），并明确“只输出 JSON”。
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        history.AddUserMessage(BuildTextModeUserInstruction(batchSize, json));
        return history;
    }

    private string? GetGuardPrompt(bool usePlugin)
    {
        if (_guardPromptProvider is null)
            return null;

        return usePlugin
            ? _guardPromptProvider.GetToolGuard()
            : _guardPromptProvider.GetJsonGuard();
    }

    private static string BuildToolModeUserInstruction(int batchSize)
    {
        return
            $"请基于已注入的 context_snapshot（工具结果 JSON，包含 recent_history/scores 等）生成本批次 {batchSize} 道题。" +
            "避免与 recent_history 中题目重复或高度相似。最终必须调用 submit_questions 提交题目列表。";
    }

    private static string BuildTextModeUserInstruction(int batchSize, string contextSnapshotJson)
    {
        return
            $"请基于以下 context_snapshot 生成本批次 {batchSize} 道题。" +
            "避免与 recent_history 中题目重复或高度相似。" +
            "只输出 JSON（不要 Markdown、不要解释、不要额外文本）。\n" +
            "context_snapshot:\n" +
            contextSnapshotJson;
    }

    private static InjectedContextSnapshot BuildContextPayload(ContextSnapshot snapshot)
    {
        var answeredCount = snapshot.AnsweredQuestions.Count;
        var remaining = snapshot.Plan.Config.QuestionCount - answeredCount;
        if (remaining < 0) remaining = 0;

        return new InjectedContextSnapshot(
            snapshot.Plan.TemplateId,
            snapshot.Plan.Config,
            BuildInjectedProfile(snapshot.Plan.Profile),
            new InjectedProgress(
                answeredCount,
                remaining,
                snapshot.Scores,
                snapshot.QuestionTypeCounts),
            BuildRecentHistory(snapshot.AnsweredQuestions));
    }

    private static InjectedUserProfile BuildInjectedProfile(UserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return new InjectedUserProfile(
            profile.Age,
            NormalizeText(profile.Gender, MaxProfileTextLength),
            NormalizeText(profile.Career, MaxProfileTextLength),
            NormalizeText(profile.Background, MaxProfileTextLength),
            ExpandFocus(profile.Focus),
            NormalizeText(profile.CustomStory, MaxProfileTextLength));
    }

    private static string? NormalizeText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string[] ExpandFocus(ContextFocus focus)
    {
        // focus 在领域模型中是位掩码；注入给 LLM 时展开成字符串数组，减少“数值含义不清”。
        if (focus == ContextFocus.None)
            return [];

        var list = new List<string>(3);
        if (focus.HasFlag(ContextFocus.Career)) list.Add(nameof(ContextFocus.Career));
        if (focus.HasFlag(ContextFocus.Relationship)) list.Add(nameof(ContextFocus.Relationship));
        if (focus.HasFlag(ContextFocus.Growth)) list.Add(nameof(ContextFocus.Growth));
        return list.ToArray();
    }

    private static IReadOnlyList<InjectedHistoryItem> BuildRecentHistory(IReadOnlyList<AnsweredQuestionSnapshot> answered)
    {
        if (answered.Count == 0)
            return Array.Empty<InjectedHistoryItem>();

        // 只取最近 N 条，且保持“从旧到新”的顺序，便于模型理解演进上下文。
        var take = Math.Min(RecentHistoryMaxItems, answered.Count);
        var start = answered.Count - take;

        var list = new List<InjectedHistoryItem>(take);
        for (var i = start; i < answered.Count; i++)
        {
            var item = answered[i];
            list.Add(new InjectedHistoryItem(
                item.Question.Type.ToString(),
                Truncate(item.Question.Text, MaxQuestionTextLength),
                BuildUserAnswerText(item.Question, item.Answer)));
        }

        return list;
    }

    private static string BuildUserAnswerText(Question question, UserAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(answer);

        if (answer.IsEmpty)
            return "(未作答)";

        // 文本类题目：直接用可读格式（含多填空拼接）；并做长度截断。
        if (!question.IsChoiceType)
            return Truncate(answer.ToDisplayString() ?? string.Empty, MaxUserAnswerTextLength);

        if (answer.Values.IsDefaultOrEmpty)
            return "(未作答)";

        // 选择类题目：将 optionId 尽量映射为 option 文本（例如 "A:更喜欢热闹"），否则模型看不懂 "A/B"。
        var parts = new List<string>(answer.Values.Length);
        for (var i = 0; i < answer.Values.Length; i++)
        {
            var optionId = answer.Values[i]?.Trim();
            if (string.IsNullOrWhiteSpace(optionId))
                continue;

            var optionText = question.GetOption(optionId)?.Text;
            optionText = string.IsNullOrWhiteSpace(optionText) ? null : optionText.Trim();

            parts.Add(optionText is null ? optionId : $"{optionId}:{optionText}");
        }

        if (parts.Count == 0)
            return "(未作答)";

        return Truncate(string.Join("; ", parts), MaxUserAnswerTextLength);
    }

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private sealed record InjectedContextSnapshot(
        [property: JsonPropertyName("assessment")]
        // 直接复用领域模型的 Assessment/Config：避免重复定义 schema，同时保留其 JsonPropertyName 映射。
        Assessment Assessment,
        [property: JsonPropertyName("config")]
        AssessmentConfig Config,
        [property: JsonPropertyName("profile")]
        InjectedUserProfile Profile,
        [property: JsonPropertyName("progress")]
        InjectedProgress Progress,
        [property: JsonPropertyName("recent_history")]
        IReadOnlyList<InjectedHistoryItem> RecentHistory);

    private sealed record InjectedUserProfile(
        [property: JsonPropertyName("age")]
        int? Age,
        [property: JsonPropertyName("gender")]
        string? Gender,
        [property: JsonPropertyName("career")]
        string? Career,
        [property: JsonPropertyName("bg")]
        string? Background,
        [property: JsonPropertyName("focus")]
        IReadOnlyList<string> Focus,
        [property: JsonPropertyName("story")]
        string? CustomStory);

    private sealed record InjectedProgress(
        [property: JsonPropertyName("answered_count")]
        int AnsweredCount,
        [property: JsonPropertyName("remaining_count")]
        int RemainingCount,
        [property: JsonPropertyName("scores")]
        IReadOnlyDictionary<string, double> Scores,
        [property: JsonPropertyName("question_type_counts")]
        IReadOnlyDictionary<QuestionType, int> QuestionTypeCounts);

    private sealed record InjectedHistoryItem(
        [property: JsonPropertyName("q_type")]
        string QuestionType,
        [property: JsonPropertyName("q_text")]
        string QuestionText,
        [property: JsonPropertyName("user_ans")]
        string UserAnswer);
}
