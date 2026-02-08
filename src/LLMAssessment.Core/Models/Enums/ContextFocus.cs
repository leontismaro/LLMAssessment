namespace LLMAssessment.Core.Models.Enums;

/// <summary>
///     用户的关注领域偏好。使用位掩码实现多选。
/// </summary>
[Flags]
public enum ContextFocus : byte
{
    None = 0,

    /// <summary>职场与事业</summary>
    Career = 1 << 0,

    /// <summary>人际与情感关系</summary>
    Relationship = 1 << 1,

    /// <summary>学习与个人成长</summary>
    Growth = 1 << 2,

    /// <summary>全选/综合</summary>
    All = Career | Relationship | Growth
}