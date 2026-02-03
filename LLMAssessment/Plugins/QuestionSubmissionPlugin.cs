using System.ComponentModel;
using LLMAssessment.Models;
using LLMAssessment.Models.Dto;
using Microsoft.SemanticKernel;

namespace LLMAssessment.Plugins;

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
    [Description("提交题目列表，系统将据此生成下一批题目。")]
    public string SubmitQuestions([Description("题目列表，按输出顺序排列。")] List<QuestionPayload> questions)
    {
        if (questions is null || questions.Count == 0)
            throw new ArgumentException("题目列表不能为空", nameof(questions));

        _questions.Clear();
        _questions.AddRange(questions.Select(payload => payload.ToQuestion()));
        return "OK";
    }
}
