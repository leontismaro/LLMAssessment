using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json.Serialization;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;

namespace LLMAssessment.Core.Models;

/// <summary>
///     题目聚合根。
///     <para>
///         <b>核心职责：</b>
///         <list type="bullet">
///             <item>封装题目的完整定义（题干、类型、选项、约束）</item>
///             <item>验证答案是否符合本题的业务规则</item>
///             <item>提供选项查询能力</item>
///         </list>
///     </para>
/// </summary>
[Description("测评题目聚合根，包含题干、类型、选项及验证逻辑。")]
public sealed record Question
{
    #region 核心属性

    /// <summary>
    ///     题目唯一标识符。
    /// </summary>
    [JsonPropertyName("id")]
    [Description("题目唯一标识符 (如 'Q1', 'MBTI_01')")]
    public required string Id { get; init; }

    /// <summary>
    ///     题目文本内容。
    /// </summary>
    [JsonPropertyName("text")]
    [Description("题目的完整文本内容")]
    public required string Text { get; init; }

    /// <summary>
    ///     题目类型。
    /// </summary>
    [JsonPropertyName("type")]
    [Description("题目类型")]
    public required QuestionType Type { get; init; }

    /// <summary>
    ///     选项列表（不可变）。
    /// </summary>
    [JsonPropertyName("options")]
    [Description("选项列表，开放题/填空题可能为空")]
    public ImmutableArray<QuestionOption> Options { get; init; } = ImmutableArray<QuestionOption>.Empty;

    #endregion

    #region 约束配置

    /// <summary>
    ///     【多选题】最少选择数量，默认 0（允许不选）。
    /// </summary>
    [JsonPropertyName("min_select")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MinSelections { get; init; }

    /// <summary>
    ///     【多选题】最多选择数量，默认无限制。
    /// </summary>
    [JsonPropertyName("max_select")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxSelections { get; init; }

    /// <summary>
    ///     【填空题】期望的输入框数量。
    ///     若未指定，则不验证数量匹配。
    /// </summary>
    [JsonPropertyName("slot_count")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExpectedSlotCount { get; init; }

    /// <summary>
    ///     【文本类题目】单个输入框的最大字符长度。
    /// </summary>
    [JsonPropertyName("max_len")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLength { get; init; }

    /// <summary>
    ///     【文本类题目】输入框占位提示。
    /// </summary>
    [JsonPropertyName("placeholder")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    /// <summary>
    ///     是否允许跳过（不作答）。
    /// </summary>
    [JsonPropertyName("optional")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsOptional { get; init; }

    #endregion

    #region 派生属性

    private HashSet<string>? _optionIdSet;

    /// <summary>
    ///     选项 ID 的哈希集合（O(1) 查找，延迟初始化）。
    /// </summary>
    [JsonIgnore]
    private HashSet<string> OptionIdSet
        => _optionIdSet ??= Options.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    ///     判断是否为选择类题目（单选/多选/李克特）。
    /// </summary>
    [JsonIgnore]
    public bool IsChoiceType => Type is QuestionType.SingleChoice
        or QuestionType.MultipleChoice
        or QuestionType.LikertScale;

    /// <summary>
    ///     判断是否为文本类题目（开放题/填空题）。
    /// </summary>
    [JsonIgnore]
    public bool IsTextType => Type is QuestionType.OpenEnded
        or QuestionType.FillInTheBlank;

    #endregion

    #region 选项查询

    /// <summary>
    ///     检查选项 ID 是否存在于本题。
    /// </summary>
    /// <param name="optionId">待检查的选项 ID</param>
    /// <returns>存在返回 true</returns>
    public bool ContainsOption(string optionId)
    {
        return OptionIdSet.Contains(optionId);
    }

    /// <summary>
    ///     根据 ID 获取选项详情。
    /// </summary>
    /// <param name="optionId">选项 ID</param>
    /// <returns>选项对象，不存在返回 null</returns>
    public QuestionOption? GetOption(string optionId)
    {
        return Options.FirstOrDefault(o => o.Id == optionId);
    }

    #endregion

    #region 答案验证

    /// <summary>
    ///     验证用户答案是否符合本题的业务规则。
    ///     <para>
    ///         <b>验证内容：</b>
    ///         <list type="bullet">
    ///             <item>类型匹配：答案类型必须与题目类型一致</item>
    ///             <item>选项存在性：选择的 OptionId 必须存在于题目选项中</item>
    ///             <item>数量约束：多选题的选择数量必须在 [MinSelections, MaxSelections] 范围内</item>
    ///             <item>填空匹配：填空题的输入数量必须等于 ExpectedSlotCount</item>
    ///             <item>长度约束：文本输入不得超过 MaxLength</item>
    ///         </list>
    ///     </para>
    /// </summary>
    /// <param name="answer">待验证的用户答案</param>
    /// <returns>验证结果，包含所有发现的错误</returns>
    public ValidationResult ValidateAnswer(UserAnswer answer)
    {
        // 前置：结构自检
        var structureResult = answer.ValidateStructure();
        if (!structureResult) return structureResult;

        // 前置：题目 ID 匹配
        if (!string.Equals(Id, answer.QuestionId, StringComparison.Ordinal))
            return ValidationResult.Fail($"答案的 QuestionId '{answer.QuestionId}' 与题目 '{Id}' 不匹配");

        // 前置：类型匹配
        if (Type != answer.Type)
            return ValidationResult.Fail($"答案类型 '{answer.Type}' 与题目类型 '{Type}' 不匹配");

        // 空答案处理
        if (answer.IsEmpty)
            return IsOptional
                ? ValidationResult.Success()
                : ValidationResult.Fail("此题为必答题，不能留空");

        // 按题型分派验证
        return Type switch
        {
            QuestionType.SingleChoice => ValidateSingleChoice(answer),
            QuestionType.MultipleChoice => ValidateMultipleChoice(answer),
            QuestionType.LikertScale => ValidateLikertScale(answer),
            QuestionType.OpenEnded => ValidateOpenEnded(answer),
            QuestionType.FillInTheBlank => ValidateFillInTheBlank(answer),
            _ => ValidationResult.Fail($"未知的题目类型: {Type}")
        };
    }

    /// <summary>
    ///     验证单选题答案。
    /// </summary>
    private ValidationResult ValidateSingleChoice(UserAnswer answer)
    {
        var errors = new List<string>(2);

        if (answer.Values.Length != 1)
            errors.Add($"单选题必须选择恰好 1 个选项，实际选择了 {answer.Values.Length} 个");

        var optionId = answer.GetSingleValue();
        if (string.IsNullOrWhiteSpace(optionId))
            errors.Add("选项 ID 不能为空");
        else if (!ContainsOption(optionId))
            errors.Add($"选项 '{optionId}' 不存在于题目 '{Id}' 的选项列表中");

        return errors.Count == 0 ? ValidationResult.Success() : ValidationResult.Fail(errors);
    }

    /// <summary>
    ///     验证多选题答案。
    /// </summary>
    private ValidationResult ValidateMultipleChoice(UserAnswer answer)
    {
        var errors = new List<string>(4);
        var count = answer.Values.Length;

        // 数量约束
        var min = MinSelections ?? 0;
        var max = MaxSelections ?? int.MaxValue;

        if (count < min)
            errors.Add($"多选题至少需要选择 {min} 项，实际选择了 {count} 项");

        if (count > max)
            errors.Add($"多选题最多允许选择 {max} 项，实际选择了 {count} 项");

        // 选项存在性 + 去重检查
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < answer.Values.Length; i++)
        {
            var optionId = answer.Values[i];

            if (string.IsNullOrWhiteSpace(optionId))
            {
                errors.Add($"选项[{i}] 的 ID 不能为空");
                continue;
            }

            if (!seen.Add(optionId))
            {
                errors.Add($"选项 '{optionId}' 被重复选择");
                continue;
            }

            if (!ContainsOption(optionId))
                errors.Add($"选项 '{optionId}' 不存在于题目 '{Id}' 的选项列表中");
        }

        return errors.Count == 0 ? ValidationResult.Success() : ValidationResult.Fail(errors);
    }

    /// <summary>
    ///     验证李克特量表答案（复用单选逻辑）。
    /// </summary>
    private ValidationResult ValidateLikertScale(UserAnswer answer)
    {
        return ValidateSingleChoice(answer);
    }

    /// <summary>
    ///     验证开放题答案。
    /// </summary>
    private ValidationResult ValidateOpenEnded(UserAnswer answer)
    {
        if (answer.Values.Length != 1)
            return ValidationResult.Fail($"开放题只能有 1 个输入，实际有 {answer.Values.Length} 个");

        var text = answer.GetSingleValue() ?? string.Empty;

        if (MaxLength.HasValue && text.Length > MaxLength.Value)
            return ValidationResult.Fail($"输入内容长度 {text.Length} 超过限制 {MaxLength.Value}");

        return ValidationResult.Success();
    }

    /// <summary>
    ///     验证填空题答案。
    /// </summary>
    private ValidationResult ValidateFillInTheBlank(UserAnswer answer)
    {
        var errors = new List<string>(2);

        // 填空位数量匹配
        if (ExpectedSlotCount.HasValue && answer.Values.Length != ExpectedSlotCount.Value)
            errors.Add($"填空题期望 {ExpectedSlotCount.Value} 个输入，实际提供了 {answer.Values.Length} 个");

        // 长度约束（逐项检查）
        if (MaxLength.HasValue)
            for (var i = 0; i < answer.Values.Length; i++)
            {
                var text = answer.Values[i];
                if (text.Length > MaxLength.Value)
                    errors.Add($"填空[{i + 1}] 内容长度 {text.Length} 超过限制 {MaxLength.Value}");
            }

        return errors.Count == 0 ? ValidationResult.Success() : ValidationResult.Fail(errors);
    }

    #endregion
}

#region QuestionOption - 值对象

/// <summary>
///     题目选项值对象。
/// </summary>
[Description("题目选项，包含文本和计分规则。")]
public sealed record QuestionOption(
    [property: JsonPropertyName("id")]
    [property: Description("选项 ID (如 'A', 'B', '1')")]
    string Id,
    [property: JsonPropertyName("text")]
    [property: Description("选项显示文本")]
    string Text,
    [property: JsonPropertyName("scores")]
    [property: Description("计分规则：Key 为极点 ID，Value 为分值")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    ImmutableDictionary<string, double>? Scores = null
)
{
    /// <summary>
    ///     获取指定极点的分值。
    /// </summary>
    /// <param name="poleId">极点 ID（如 'E', 'I'）</param>
    /// <returns>分值，不存在返回 0</returns>
    public double GetScore(string poleId)
    {
        return Scores?.GetValueOrDefault(poleId) ?? 0;
    }
}

#endregion