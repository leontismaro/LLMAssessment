using System.Text.Json.Serialization;

namespace LLMAssessment.Core.Models;

/// <summary>
///     测评类型。直接决定了后续的算分逻辑和题目库选择。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestType
{
    Jungian8Functions = 0, // 荣格八维
    MBTI = 1, // 16型人格
    BigFive = 2, // 大五人格 (预留)
    Custom = 3 // 自定义
}