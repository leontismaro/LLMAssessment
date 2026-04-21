using System.ComponentModel;
using LLMAssessment.Core.Models.Dto;
using Microsoft.SemanticKernel;

namespace LLMAssessment.Core.Plugins;

/// <summary>
///     LLM 结果分析提交插件。
/// </summary>
[Description("提交结构化测评结果。")]
public sealed class ResultAnalysisSubmissionPlugin
{
    /// <summary>
    ///     已提交结果。
    /// </summary>
    public ResultAnalysisPayload? Result { get; private set; }

    /// <summary>
    ///     提交结果对象。
    /// </summary>
    /// <param name="result">结果对象（禁止传 JSON 字符串）</param>
    [KernelFunction("submit_result")]
    [Description(
        "提交结构化结果对象。result 必须是 JSON object，不可把对象再次序列化成字符串。对象需包含 title/summary/sections/raw_text。")]
    public string SubmitResult(
        [Description("结构化结果对象，禁止将对象再次序列化为字符串。")]
        ResultAnalysisPayload result)
    {
        ArgumentNullException.ThrowIfNull(result);
        Result = result;
        return "OK";
    }
}
