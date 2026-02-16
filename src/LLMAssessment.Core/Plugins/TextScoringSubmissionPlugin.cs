using System.ComponentModel;
using LLMAssessment.Core.Models.Dto;
using Microsoft.SemanticKernel;

namespace LLMAssessment.Core.Plugins;

/// <summary>
///     LLM 文本题评分提交插件。
/// </summary>
[Description("提交文本题评分结果。")]
public sealed class TextScoringSubmissionPlugin
{
    private readonly List<TextScoringResult> _results = [];

    /// <summary>
    ///     已提交评分结果。
    /// </summary>
    public IReadOnlyList<TextScoringResult> Results => _results;

    /// <summary>
    ///     提交评分结果列表。
    /// </summary>
    /// <param name="results">评分结果列表</param>
    [KernelFunction("submit_text_scores")]
    [Description(
        "提交文本题评分结果。results 必须是 JSON 数组，元素需包含 answer_record_id，成功项需包含 score_delta，失败项需包含 error_message。")]
    public string SubmitTextScores(
        [Description("评分结果列表，禁止将数组再次序列化为字符串。")]
        List<TextScoringResult> results)
    {
        if (results is null || results.Count == 0)
            throw new ArgumentException("评分结果不能为空。", nameof(results));

        _results.Clear();
        foreach (var result in results)
        {
            if (result.AnswerRecordId <= 0)
                throw new ArgumentException("answer_record_id 必须为正整数。", nameof(results));

            _results.Add(result);
        }

        return "OK";
    }
}
