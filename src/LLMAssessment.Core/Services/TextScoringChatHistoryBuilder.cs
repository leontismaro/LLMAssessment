using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.SessionRuntime;
using LLMAssessment.Core.Utilities;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Core.Services;

/// <summary>
///     文本题评分对话历史构建器。
/// </summary>
public sealed class TextScoringChatHistoryBuilder : ITextScoringChatHistoryBuilder
{
    private const string ContextToolPluginName = "text_scoring";
    private const string ContextToolFunctionName = "scoring_context_snapshot";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IGuardPromptProvider? _guardPromptProvider;

    public TextScoringChatHistoryBuilder(IGuardPromptProvider? guardPromptProvider = null)
    {
        _guardPromptProvider = guardPromptProvider;
    }

    /// <inheritdoc />
    public ChatHistory Build(
        string systemPrompt,
        ContextSnapshot snapshot,
        IReadOnlyList<TextScoringWorkItem> workItems,
        bool usePlugin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemPrompt);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(workItems);

        var history = new ChatHistory();

        var guard = GetGuardPrompt(usePlugin);
        if (!string.IsNullOrWhiteSpace(guard))
            history.AddSystemMessage(guard);

        history.AddSystemMessage(systemPrompt);

        var payload = new TextScoringContextPayload(
            snapshot.Plan.TemplateDefinition,
            snapshot.Plan.Config,
            BuildProgress(snapshot),
            BuildWorkItems(workItems));

        if (usePlugin)
        {
            ToolCallHistoryBuilder.AppendToolPair(
                history,
                ContextToolFunctionName,
                payload,
                ContextToolPluginName);

            history.AddAssistantMessage("已接收评分上下文，我将调用 submit_text_scores 返回结构化评分。");
            history.AddUserMessage("请严格按上下文中的 scoring_items 完成评分并调用 submit_text_scores 提交结果。");
            return history;
        }

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        history.AddUserMessage(
            "请根据以下 scoring_context 对每个 scoring_item 评分。只输出 JSON，禁止输出 Markdown 或解释文本。\n" +
            "输出格式：{\"results\":[{\"answer_record_id\":1,\"is_successful\":true,\"score_delta\":{\"E\":1},\"feedback\":\"...\"}]}\n" +
            "scoring_context:\n" +
            json);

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

    private static TextScoringProgress BuildProgress(ContextSnapshot snapshot)
    {
        var answeredCount = snapshot.AnsweredQuestions.Count;
        var remaining = snapshot.Plan.Config.QuestionCount - answeredCount;
        if (remaining < 0)
            remaining = 0;

        return new TextScoringProgress(
            answeredCount,
            remaining,
            snapshot.Scores,
            snapshot.QuestionTypeCounts);
    }

    private static IReadOnlyList<TextScoringInputItem> BuildWorkItems(IReadOnlyList<TextScoringWorkItem> workItems)
    {
        if (workItems.Count == 0)
            return Array.Empty<TextScoringInputItem>();

        var items = new List<TextScoringInputItem>(workItems.Count);
        foreach (var workItem in workItems)
        {
            var answerValues = workItem.Answer.Values.IsDefaultOrEmpty
                ? Array.Empty<string>()
                : workItem.Answer.Values.Select(value => value ?? string.Empty).ToArray();

            items.Add(new TextScoringInputItem(
                workItem.AnswerRecordId,
                workItem.Question.Id,
                workItem.Question.Type,
                workItem.Question.Text,
                answerValues,
                workItem.Answer.ToDisplayString() ?? "(未作答)",
                workItem.AnsweredAtUtc,
                workItem.ElapsedMs));
        }

        return items;
    }

    private sealed record TextScoringContextPayload(
        [property: JsonPropertyName("assessment")]
        AssessmentDefinition AssessmentDefinition,
        [property: JsonPropertyName("config")]
        AssessmentConfig Config,
        [property: JsonPropertyName("progress")]
        TextScoringProgress Progress,
        [property: JsonPropertyName("scoring_items")]
        IReadOnlyList<TextScoringInputItem> ScoringItems);

    private sealed record TextScoringProgress(
        [property: JsonPropertyName("answered_count")]
        int AnsweredCount,
        [property: JsonPropertyName("remaining_count")]
        int RemainingCount,
        [property: JsonPropertyName("scores")]
        IReadOnlyDictionary<string, double> Scores,
        [property: JsonPropertyName("question_type_counts")]
        IReadOnlyDictionary<QuestionType, int> QuestionTypeCounts);

    private sealed record TextScoringInputItem(
        [property: JsonPropertyName("answer_record_id")]
        long AnswerRecordId,
        [property: JsonPropertyName("question_id")]
        string QuestionId,
        [property: JsonPropertyName("question_type")]
        QuestionType QuestionType,
        [property: JsonPropertyName("question_text")]
        string QuestionText,
        [property: JsonPropertyName("answer_values")]
        IReadOnlyList<string> AnswerValues,
        [property: JsonPropertyName("answer_display")]
        string AnswerDisplay,
        [property: JsonPropertyName("answered_at_utc")]
        DateTimeOffset AnsweredAtUtc,
        [property: JsonPropertyName("elapsed_ms")]
        long ElapsedMs);
}
