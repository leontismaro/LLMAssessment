using System.ComponentModel;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Dto;
using Microsoft.SemanticKernel;

namespace LLMAssessment.Core.Plugins;

/// <summary>
///     LLM 题目提交插件。
/// </summary>
[Description("提交由 LLM 生成的题目列表。")]
public sealed class QuestionSubmissionPlugin
{
    private readonly List<Question> _questions = [];

    /// <summary>
    ///     已提交的题目列表。
    /// </summary>
    public IReadOnlyList<Question> Questions => _questions;

    /// <summary>
    ///     提交题目列表。
    /// </summary>
    /// <param name="questions">题目列表（必须包含完整题目）</param>
    [KernelFunction("submit_questions")]
    [Description(
        "提交题目列表。SingleChoice/MultipleChoice/LikertScale 必须提供 options；MultipleChoice 需 min_select/max_select；OpenEnded 不需要 options，可用 max_len/placeholder；FillInTheBlank 需 slot_count，可用 placeholder；所有题目必须包含 id/text/type，optional 表示可跳过。重要：questions 参数必须是 JSON 数组（array），禁止把数组再次序列化为字符串（不要传 \"questions\":\"[...]\"）。")]
    public string SubmitQuestions(
        [Description(
            "题目列表，按输出顺序排列；必须是 JSON 数组（array），例如：\"questions\": [{...}]；禁止：\"questions\": \"[{...}]\"。包含 id/text/type，选项题需 options，多选题需 min_select/max_select，填空题需 slot_count。")]
        List<QuestionPayload> questions)
    {
        if (questions is null || questions.Count == 0)
            throw new ArgumentException("题目列表不能为空", nameof(questions));

        _questions.Clear();
        _questions.AddRange(questions.Select(payload => payload.ToQuestion()));
        return "OK";
    }
}