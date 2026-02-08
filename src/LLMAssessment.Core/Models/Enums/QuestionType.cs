using System.ComponentModel;
using System.Text.Json.Serialization;

namespace LLMAssessment.Core.Models.Enums;

#region 统一枚举

/// <summary>
///     题目/答案类型统一枚举。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum QuestionType
{
    /// <summary>
    ///     单选题：有且仅有一个选项被选中。
    /// </summary>
    [Description("单选题")] SingleChoice,

    /// <summary>
    ///     多选题：可选择多个选项，受 MinSelections/MaxSelections 约束。
    /// </summary>
    [Description("多选题")] MultipleChoice,

    /// <summary>
    ///     李克特量表：本质是单选，但语义上表示程度（1-5 或 1-7）。
    /// </summary>
    [Description("李克特量表")] LikertScale,

    /// <summary>
    ///     开放题：自由文本输入，单个输入框。
    /// </summary>
    [Description("开放题")] OpenEnded,

    /// <summary>
    ///     填空题：多个输入框，按顺序填写。
    /// </summary>
    [Description("填空题")] FillInTheBlank
}

#endregion