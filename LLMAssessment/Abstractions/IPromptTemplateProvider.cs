using LLMAssessment.Models;

namespace LLMAssessment.Abstractions;

/// <summary>
///     Prompt 模板提供者：负责根据模板标识获取模板内容（可包含缓存与文件定位策略）。
/// </summary>
public interface IPromptTemplateProvider
{
    /// <summary>
    ///     根据模板标识获取模板。
    /// </summary>
    /// <param name="promptKey">模板标识（可为相对或绝对路径）</param>
    /// <returns>解析后的 <see cref="PromptTemplate"/></returns>
    PromptTemplate GetTemplate(string promptKey);
}
