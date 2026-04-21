using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.SessionPersistence;
using LLMAssessment.Core.Utilities;
using Microsoft.SemanticKernel.ChatCompletion;

namespace LLMAssessment.Core.Services;

/// <summary>
///     结果分析对话历史构建器。
/// </summary>
public sealed class ResultAnalysisChatHistoryBuilder : IResultAnalysisChatHistoryBuilder
{
    private const int MaxAnswerItems = 40;
    private const int MaxQuestionTextLength = 320;
    private const int MaxAnswerTextLength = 360;
    private const int MaxFeedbackLength = 240;
    private const string ContextToolPluginName = "result_analysis";
    private const string ContextToolFunctionName = "result_analysis_context_snapshot";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IGuardPromptProvider? _guardPromptProvider;

    public ResultAnalysisChatHistoryBuilder(IGuardPromptProvider? guardPromptProvider = null)
    {
        _guardPromptProvider = guardPromptProvider;
    }

    /// <inheritdoc />
    public ChatHistory Build(
        string systemPrompt,
        SessionSnapshot snapshot,
        bool usePlugin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemPrompt);
        ArgumentNullException.ThrowIfNull(snapshot);

        var history = new ChatHistory();
        var guard = GetGuardPrompt(usePlugin);
        if (!string.IsNullOrWhiteSpace(guard))
            history.AddSystemMessage(guard);

        history.AddSystemMessage(systemPrompt);

        var payload = BuildContextPayload(snapshot);
        if (usePlugin)
        {
            ToolCallHistoryBuilder.AppendToolPair(
                history,
                ContextToolFunctionName,
                payload,
                ContextToolPluginName);

            history.AddAssistantMessage("已收到结果分析上下文，我将调用 submit_result 提交结构化结果。");
            history.AddUserMessage("请严格依据上下文完成分析并调用 submit_result。");
            return history;
        }

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        history.AddUserMessage(
            "请根据以下 result_context 生成结构化结果。仅输出 JSON，不要输出 Markdown 或额外解释。\n" +
            "输出格式：{\"title\":\"...\",\"summary\":\"...\",\"sections\":[...],\"raw_text\":\"...\"}\n" +
            "result_context:\n" +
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

    private static ResultAnalysisContextPayload BuildContextPayload(SessionSnapshot snapshot)
    {
        var targetQuestionCount = Math.Max(snapshot.Plan.Config.QuestionCount, 0);
        var answeredCount = snapshot.Answers.Count;
        var completionRate = targetQuestionCount <= 0
            ? 0
            : Math.Min(1d, answeredCount / (double)targetQuestionCount);

        var poleScores = BuildPoleScores(snapshot);
        var questionTypeCounts = BuildQuestionTypeCounts(snapshot);

        return new ResultAnalysisContextPayload(
            snapshot.Plan.TemplateDefinition,
            snapshot.Plan.Config,
            BuildInjectedProfile(snapshot.Plan.Profile),
            new ResultProgress(
                answeredCount,
                targetQuestionCount,
                completionRate,
                poleScores,
                questionTypeCounts),
            BuildAnswerItems(snapshot.Answers));
    }

    private static IReadOnlyDictionary<string, double> BuildPoleScores(SessionSnapshot snapshot)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var pole in snapshot.Plan.TemplateDefinition.Poles)
            result[pole.Id] = 0;

        foreach (var answer in snapshot.Answers)
        {
            if (answer.ScoreDelta is null || answer.ScoreDelta.Count == 0)
                continue;

            foreach (var (key, value) in answer.ScoreDelta)
            {
                if (string.IsNullOrWhiteSpace(key))
                    continue;

                result.TryGetValue(key, out var existing);
                result[key] = existing + value;
            }
        }

        return result;
    }

    private static IReadOnlyDictionary<QuestionType, int> BuildQuestionTypeCounts(SessionSnapshot snapshot)
    {
        var counts = new Dictionary<QuestionType, int>();
        foreach (var answer in snapshot.Answers)
        {
            var type = answer.Question.Type;
            counts.TryGetValue(type, out var existing);
            counts[type] = existing + 1;
        }

        return counts;
    }

    private static IReadOnlyList<ResultAnswerItem> BuildAnswerItems(IReadOnlyList<SessionAnswerSnapshot> answers)
    {
        if (answers.Count == 0)
            return Array.Empty<ResultAnswerItem>();

        var take = Math.Min(answers.Count, MaxAnswerItems);
        var start = answers.Count - take;
        var list = new List<ResultAnswerItem>(take);
        for (var i = start; i < answers.Count; i++)
        {
            var answer = answers[i];
            var values = answer.Answer.Values.IsDefaultOrEmpty
                ? Array.Empty<string>()
                : answer.Answer.Values.Select(value => value ?? string.Empty).ToArray();

            list.Add(new ResultAnswerItem(
                answer.AnswerRecordId,
                answer.Question.Id,
                answer.Question.Type,
                Truncate(answer.Question.Text, MaxQuestionTextLength),
                values,
                BuildUserAnswerText(answer.Question, answer.Answer),
                answer.ScoreDelta,
                TruncateOrNull(answer.Feedback, MaxFeedbackLength),
                answer.ScoringStatus.ToString(),
                answer.AnsweredAtUtc,
                answer.ElapsedMs));
        }

        return list;
    }

    private static string BuildUserAnswerText(Question question, UserAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(answer);

        if (answer.IsEmpty)
            return "(未作答)";

        if (!question.IsChoiceType)
            return Truncate(answer.ToDisplayString() ?? string.Empty, MaxAnswerTextLength);

        if (answer.Values.IsDefaultOrEmpty)
            return "(未作答)";

        var parts = new List<string>(answer.Values.Length);
        foreach (var optionId in answer.Values)
        {
            var normalizedOptionId = optionId?.Trim();
            if (string.IsNullOrWhiteSpace(normalizedOptionId))
                continue;

            var optionText = question.GetOption(normalizedOptionId)?.Text;
            optionText = string.IsNullOrWhiteSpace(optionText) ? null : optionText.Trim();
            parts.Add(optionText is null ? normalizedOptionId : $"{normalizedOptionId}:{optionText}");
        }

        if (parts.Count == 0)
            return "(未作答)";

        return Truncate(string.Join("; ", parts), MaxAnswerTextLength);
    }

    private static InjectedUserProfile BuildInjectedProfile(UserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return new InjectedUserProfile(
            profile.Age,
            NormalizeText(profile.Gender, 120),
            NormalizeText(profile.Career, 240),
            NormalizeText(profile.Background, 600),
            ExpandFocus(profile.Focus),
            NormalizeText(profile.CustomStory, 600));
    }

    private static string? NormalizeText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static IReadOnlyList<string> ExpandFocus(ContextFocus focus)
    {
        if (focus == ContextFocus.None)
            return Array.Empty<string>();

        var list = new List<string>(3);
        if (focus.HasFlag(ContextFocus.Career))
            list.Add(nameof(ContextFocus.Career));
        if (focus.HasFlag(ContextFocus.Relationship))
            list.Add(nameof(ContextFocus.Relationship));
        if (focus.HasFlag(ContextFocus.Growth))
            list.Add(nameof(ContextFocus.Growth));
        return list;
    }

    private static string? TruncateOrNull(string? value, int maxLength)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : Truncate(value.Trim(), maxLength);
    }

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private sealed record ResultAnalysisContextPayload(
        [property: JsonPropertyName("assessment")]
        AssessmentDefinition AssessmentDefinition,
        [property: JsonPropertyName("config")]
        AssessmentConfig Config,
        [property: JsonPropertyName("profile")]
        InjectedUserProfile Profile,
        [property: JsonPropertyName("progress")]
        ResultProgress Progress,
        [property: JsonPropertyName("answers")]
        IReadOnlyList<ResultAnswerItem> Answers);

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
        string? Story);

    private sealed record ResultProgress(
        [property: JsonPropertyName("answered_count")]
        int AnsweredCount,
        [property: JsonPropertyName("target_question_count")]
        int TargetQuestionCount,
        [property: JsonPropertyName("completion_rate")]
        double CompletionRate,
        [property: JsonPropertyName("pole_scores")]
        IReadOnlyDictionary<string, double> PoleScores,
        [property: JsonPropertyName("question_type_counts")]
        IReadOnlyDictionary<QuestionType, int> QuestionTypeCounts);

    private sealed record ResultAnswerItem(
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
        [property: JsonPropertyName("score_delta")]
        IReadOnlyDictionary<string, double>? ScoreDelta,
        [property: JsonPropertyName("feedback")]
        string? Feedback,
        [property: JsonPropertyName("scoring_status")]
        string ScoringStatus,
        [property: JsonPropertyName("answered_at_utc")]
        DateTimeOffset AnsweredAtUtc,
        [property: JsonPropertyName("elapsed_ms")]
        long ElapsedMs);
}
