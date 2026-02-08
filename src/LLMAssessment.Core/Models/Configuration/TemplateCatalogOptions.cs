namespace LLMAssessment.Core.Models.Configuration;

/// <summary>
///     模板目录与 SQLite 存储配置。
/// </summary>
public sealed class TemplateCatalogOptions
{
    /// <summary>
    ///     SQLite 数据库文件路径（相对路径基于 AppContext.BaseDirectory 解析）。
    /// </summary>
    public string DatabasePath { get; set; } = "state-store/llm-assessment.db";

    /// <summary>
    ///     系统测评模板目录（JSON 文件）。
    /// </summary>
    public string SystemTemplateDirectory { get; set; } = "Templates/System";

    /// <summary>
    ///     Prompt 目录（TXT 文件）。
    /// </summary>
    public string PromptDirectory { get; set; } = "Prompts";
}