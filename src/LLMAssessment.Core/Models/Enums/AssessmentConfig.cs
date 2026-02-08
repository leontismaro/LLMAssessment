using System.Text.Json.Serialization;

namespace LLMAssessment.Core.Models.Enums;

/// <summary>
///     测评系统配置。
///     仅包含控制测评流程的技术参数，不包含用户隐私信息。
/// </summary>
/// <param name="TestType">测评类型 (MBTI/Jungian等)</param>
/// <param name="QuestionCount">总题量</param>
/// <param name="LanguageCode">ISO 639-1 语言代码 (如 "zh-CN", "en-US")</param>
/// <param name="QuestionStyleHint">问题风格提示 (传递给 LLM 的 hint)</param>
/// <param name="ReportDepth">报告详细程度 (basic/detailed/professional)</param>
public sealed record AssessmentConfig(
    [property: JsonPropertyName("type")] TestType TestType,
    [property: JsonPropertyName("count")] int QuestionCount,
    [property: JsonPropertyName("lang")] string LanguageCode,
    [property: JsonPropertyName("style_hint")]
    string QuestionStyleHint
    // [property: JsonPropertyName("depth")] string ReportDepth
)
{
    /// <summary>
    ///     默认配置：60 题 MBTI，简体中文，直接问答，标准模式，基础报告。
    ///     适用于快速测试或新用户首次体验。
    /// </summary>
    public static AssessmentConfig Default => new(
        TestType.MBTI,
        60,
        "zh-CN",
        QuestionStyles.Direct
    );
}