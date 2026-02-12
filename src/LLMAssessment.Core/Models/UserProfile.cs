using System.Text.Json.Serialization;
using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.Core.Models;

/// <summary>
///     用户画像与偏好。
///     这部分数据将直接注入到 LLM 的上下文中，用于生成个性化题目。
/// </summary>
/// <param name="Age">年龄 (null 表示保密)</param>
/// <param name="Gender">性别认同 (自由文本)</param>
/// <param name="Career">职业领域</param>
/// <param name="Background">文化/成长背景</param>
/// <param name="Focus">关注的领域 (位掩码)</param>
/// <param name="CustomStory">用户自述的一段印象深刻的心理故事</param>
public sealed record UserProfile(
    [property: JsonPropertyName("age")] int? Age,
    [property: JsonPropertyName("gender")] string? Gender,
    [property: JsonPropertyName("career")] string? Career,
    [property: JsonPropertyName("bg")] string? Background,
    [property: JsonPropertyName("focus")] ContextFocus Focus,
    [property: JsonPropertyName("story")] string? CustomStory
)
{
    /// <summary>
    ///     判断是否为匿名用户（所有可选字段均为空）。
    /// </summary>
    public bool IsAnonymous =>
        !Age.HasValue &&
        Focus == ContextFocus.None &&
        string.IsNullOrWhiteSpace(Gender) &&
        string.IsNullOrWhiteSpace(Career) &&
        string.IsNullOrWhiteSpace(CustomStory);

    /// <summary>
    ///     创建一个默认的匿名用户画像。
    /// </summary>
    public static UserProfile Anonymous => new(
        null,
        null,
        null,
        null,
        ContextFocus.None,
        null
    );
}
