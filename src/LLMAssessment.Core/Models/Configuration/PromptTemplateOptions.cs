namespace LLMAssessment.Core.Models.Configuration;

/// <summary>
///     为 PromptTemplateService 提供配置选项。
/// </summary>
public sealed class PromptTemplateOptions
{
    /// <summary>
    ///     获取或设置存储提示词模板文件的根目录路径。
    ///     路径可以是相对路径（相对于应用程序根目录）或绝对路径。
    ///     默认值为 "Prompts"。
    /// </summary>
    public string TemplateDirectory { get; set; } = "Prompts";

    /// <summary>
    ///     获取或设置用户模板目录的根路径（可选）。
    ///     <para>
    ///         桌面/单机部署建议指向 AppData 下的目录；Web + 账号部署通常由 DB 实现承担，不使用文件目录。
    ///     </para>
    /// </summary>
    public string? UserTemplateDirectory { get; set; }

    /// <summary>
    ///     文件缓存的有效时间。在此期间内不会重复检查磁盘文件变更。
    ///     避免在高并发下对文件系统造成过大的 stat() 压力。
    /// </summary>
    public TimeSpan FileCacheTtl { get; set; } = TimeSpan.FromSeconds(5);
}