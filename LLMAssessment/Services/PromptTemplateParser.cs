namespace LLMAssessment.Services;

/// <summary>
///     Prompt 模板解析器：负责从文本或文件解析 <see cref="LLMAssessment.Models.PromptTemplate"/>。
/// </summary>
public sealed class PromptTemplateParser
{
    private const string SeparatorToken = "---";

    /// <summary>
    ///     解析文本内容为 Prompt 模板。
    /// </summary>
    /// <param name="text">完整文本内容</param>
    /// <returns>解析得到的 <see cref="LLMAssessment.Models.PromptTemplate"/></returns>
    /// <exception cref="ArgumentNullException">text 为 null</exception>
    /// <exception cref="FormatException">存在元数据分隔符但正文为空</exception>
    public LLMAssessment.Models.PromptTemplate ParseText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        using var reader = new StringReader(text);
        var author = reader.ReadLine();
        var summary = reader.ReadLine();
        var version = reader.ReadLine();
        var separator = reader.ReadLine();

        if (author is null || summary is null || version is null || separator is null)
            return LLMAssessment.Models.PromptTemplate.CreateWithDefaults(text);

        if (!string.Equals(separator.Trim(), SeparatorToken, StringComparison.Ordinal))
            return LLMAssessment.Models.PromptTemplate.CreateWithDefaults(text);

        var content = reader.ReadToEnd();
        if (string.IsNullOrWhiteSpace(content))
            throw new FormatException("Prompt 正文不能为空。");

        return LLMAssessment.Models.PromptTemplate.Create(author, summary, version, content);
    }

    /// <summary>
    ///     解析文本文件为 Prompt 模板。
    /// </summary>
    /// <param name="filePath">文本文件路径</param>
    /// <returns>解析得到的 <see cref="LLMAssessment.Models.PromptTemplate"/></returns>
    /// <exception cref="ArgumentException">路径为空</exception>
    public LLMAssessment.Models.PromptTemplate ParseFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("文件路径不能为空", nameof(filePath));

        var text = File.ReadAllText(filePath);
        return ParseText(text);
    }
}
