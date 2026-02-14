using System.Text.Json.Serialization;

namespace LLMAssessment.Core.Models;

#region 1测评定义 (Metadata / Schema)

/// <summary>
///     [核心定义] 心理测评模板
///     定义了测评的元数据、包含的维度极点以及最终的计算规则。
/// </summary>
/// <param name="Id">测评唯一标识 (如: "MBTI_V1")</param>
/// <param name="Version">版本号 (如: "1.0.0")</param>
/// <param name="Title">测评标题</param>
/// <param name="Description">测评描述</param>
/// <param name="Instructions">作答指导</param>
/// <param name="Poles">极点符号表。定义了所有可用的计分桶。</param>
/// <param name="Rules">计算规则表。定义了极点之间如何组合成维度。</param>
/// <param name="PromptKey">
///     Prompt 模板键（可选）。
///     <para>用于在不修改 <see cref="Id" /> 的情况下绑定/复用系统模板文件。</para>
/// </param>
public record AssessmentDefinition(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("ver")] string Version,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("desc")] string Description,
    [property: JsonPropertyName("instr")] string Instructions,
    [property: JsonPropertyName("poles")] IReadOnlyList<Pole> Poles,
    [property: JsonPropertyName("rules")] IReadOnlyList<CalculationRule> Rules,
    [property: JsonPropertyName("prompt_key")]
    string? PromptKey = null
);

/// <summary>
///     [极点] 计分桶定义
/// </summary>
/// <param name="Id">极点ID (如: "E", "I")。必须在测评内唯一。</param>
/// <param name="Name">显示名称 (如: "外向")</param>
/// <param name="Description">详细描述</param>
public record Pole(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("desc")] string Description
);

/// <summary>
///     [规则] 维度计算逻辑
///     定义如何对比两个极点来计算维度得分。
/// </summary>
/// <param name="Dimension">维度代码 (如: "EI")</param>
/// <param name="PositiveId">正向极点ID (如: "E")。此极点得分增加维度值。</param>
/// <param name="NegativeId">负向极点ID (如: "I")。此极点得分减少维度值。若为单极维度可为 null。</param>
public record CalculationRule(
    [property: JsonPropertyName("dim")] string Dimension,
    [property: JsonPropertyName("pos")] string PositiveId,
    [property: JsonPropertyName("neg")] string? NegativeId
);

#endregion
