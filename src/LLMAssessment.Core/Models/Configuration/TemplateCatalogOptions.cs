namespace LLMAssessment.Core.Models.Configuration;

/// <summary>
///     模板目录与 SQLite 存储配置。
/// </summary>
public sealed class TemplateCatalogOptions
{
    /// <summary>
    ///     SQLite 数据库文件路径。
    ///     默认值位于跨平台本地应用数据目录：
    ///     <c>{LocalApplicationData}/LLMAssessment/state-store/llm-assessment.db</c>。
    /// </summary>
    public string DatabasePath { get; set; } = BuildDefaultDatabasePath();

    /// <summary>
    ///     系统测评模板目录（JSON 文件）。
    /// </summary>
    public string SystemTemplateDirectory { get; set; } = "Templates/System";

    /// <summary>
    ///     Prompt 目录（TXT 文件）。
    /// </summary>
    public string PromptDirectory { get; set; } = "Prompts";

    private static string BuildDefaultDatabasePath()
    {
        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localApplicationData))
            localApplicationData = AppContext.BaseDirectory;

        return Path.Combine(localApplicationData, "LLMAssessment", "state-store", "llm-assessment.db");
    }
}
