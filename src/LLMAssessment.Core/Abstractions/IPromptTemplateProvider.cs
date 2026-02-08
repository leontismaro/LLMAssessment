using LLMAssessment.Core.Models;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     Prompt 模板提供者：负责根据模板标识获取模板内容（可包含缓存与文件定位策略）。
/// </summary>
public interface IPromptTemplateProvider
{
    /// <summary>
    ///     根据模板标识获取模板。
    /// </summary>
    /// <param name="promptKey">模板标识（可为相对或绝对路径）</param>
    /// <param name="version">模板版本号（可选，为 null 时使用默认策略）</param>
    /// <returns>解析后的 <see cref="PromptTemplate" /></returns>
    PromptTemplate GetTemplate(string promptKey, string? version = null);

    /// <summary>
    ///     按模板版本主键获取模板。
    /// </summary>
    /// <param name="promptVersionId">模板版本主键</param>
    PromptTemplate GetTemplateByVersionId(long promptVersionId);
}