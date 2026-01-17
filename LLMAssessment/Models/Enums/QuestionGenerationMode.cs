namespace LLMAssessment.Models.Enums;

/// <summary>
///     题目生成模式。
/// </summary>
public enum QuestionGenerationMode
{
    /// <summary>优先工具调用（Function Calling）模式。</summary>
    Tool = 0,

    /// <summary>纯文本输出 JSON（禁用工具）模式。</summary>
    TextJson = 1
}