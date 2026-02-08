using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Serialization;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.Core.Models;

/// <summary>
///     用户答案值对象。
///     <para>
///         <b>职责边界：</b>
///         <list type="bullet">
///             <item>封装答案数据的不可变表示</item>
///             <item>提供结构级自检（数组非空、QuestionId 非空）</item>
///             <item>提供格式化输出能力</item>
///         </list>
///     </para>
///     <para>
///         <b>不负责：</b>业务规则验证（由 Question 聚合根负责）
///     </para>
/// </summary>
/// <param name="QuestionId">关联的题目唯一标识符</param>
/// <param name="Type">答案类型（必须与题目类型一致）</param>
/// <param name="Values">答案载荷，具体语义由 Type 决定</param>
public sealed record UserAnswer(
    [property: JsonPropertyName("qid")] string QuestionId,
    [property: JsonPropertyName("type")] QuestionType Type,
    [property: JsonPropertyName("vals")] ImmutableArray<string> Values
)
{
    private const string EmptyPlaceholder = "(未作答)";

    #region 格式化输出

    /// <summary>
    ///     获取人类可读的答案字符串。
    /// </summary>
    /// <returns>
    ///     单值直接返回；多值格式为 "[1]:内容; [2]:内容"；空答案返回 null。
    /// </returns>
    public string? ToDisplayString()
    {
        if (IsEmpty) return null;
        if (Values.Length == 1) return Values[0];

        // 预估容量：每项约 20 字符
        var sb = new StringBuilder(Values.Length * 20);

        for (var i = 0; i < Values.Length; i++)
        {
            if (i > 0) sb.Append("; ");

            var value = Values[i];
            var display = string.IsNullOrWhiteSpace(value) ? EmptyPlaceholder : value.Trim();

            sb.Append('[').Append(i + 1).Append("]:").Append(display);
        }

        return sb.ToString();
    }

    #endregion

    #region 构造与工厂方法

    /// <summary>
    ///     从原始数组创建答案（防御性拷贝）。
    /// </summary>
    public static UserAnswer Create(string questionId, QuestionType type, string[] values)
    {
        return new UserAnswer(questionId, type, values?.ToImmutableArray() ?? ImmutableArray<string>.Empty);
    }

    /// <summary>
    ///     创建单选答案的便捷方法。
    /// </summary>
    public static UserAnswer SingleChoice(string questionId, string optionId)
    {
        return new UserAnswer(questionId, QuestionType.SingleChoice, ImmutableArray.Create(optionId));
    }

    /// <summary>
    ///     创建多选答案的便捷方法。
    /// </summary>
    public static UserAnswer MultipleChoice(string questionId, params string[] optionIds)
    {
        return new UserAnswer(questionId, QuestionType.MultipleChoice, [..optionIds]);
    }

    #endregion

    #region 结构自检

    /// <summary>
    ///     判断答案是否为空（完全未作答）。
    /// </summary>
    [JsonIgnore]
    public bool IsEmpty => Values.IsDefaultOrEmpty;

    /// <summary>
    ///     结构级自检：验证数据的基本完整性。
    ///     <para>仅检查：QuestionId 非空、Values 数组存在。</para>
    ///     <para>不检查：业务规则（选项是否存在、数量是否合规）。</para>
    /// </summary>
    public ValidationResult ValidateStructure()
    {
        if (string.IsNullOrWhiteSpace(QuestionId))
            return ValidationResult.Fail("QuestionId 不能为空");

        return Values.IsDefault ? ValidationResult.Fail("Values 数组未初始化") : ValidationResult.Success();
    }

    #endregion

    #region 数据访问

    /// <summary>
    ///     获取单值答案（单选题、李克特量表、开放题）。
    /// </summary>
    /// <returns>首个值，或 null（若为空）</returns>
    public string? GetSingleValue()
    {
        return Values.IsDefaultOrEmpty ? null : Values[0];
    }

    /// <summary>
    ///     获取多值答案（多选题、填空题）。
    /// </summary>
    public IReadOnlyList<string> GetMultipleValues()
    {
        return Values.IsDefault ? Array.Empty<string>() : Values;
    }

    /// <summary>
    ///     检查是否包含指定选项（用于多选判断）。
    /// </summary>
    public bool ContainsOption(string optionId)
    {
        return !Values.IsDefault && Values.Contains(optionId);
    }

    #endregion
}