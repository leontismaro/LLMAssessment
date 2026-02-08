using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LLMAssessment.Core.Models;

/// <summary>
///     LLM 系统 Prompt 模板的领域模型
/// </summary>
[Description("LLM 系统 Prompt 模板，包含作者、简介、语义化版本与正文内容。")]
public sealed class PromptTemplate
{
    // 当 txt 仅包含正文时的默认元数据。
    private const string DefaultAuthor = "anonymous";
    private const string DefaultSummary = "未提供简介";

    private const string DefaultVersion = "0.0.1";

    // 简易的 SemVer 2.0.0 校验
    private static readonly Regex SemVerRegex = new(
        "^\\d+\\.\\d+\\.\\d+(?:-[0-9A-Za-z.-]+)?(?:\\+[0-9A-Za-z.-]+)?$",
        RegexOptions.Compiled);

    private PromptTemplate(string author, string summary, string version, string content)
    {
        Author = author;
        Summary = summary;
        Version = version;
        Content = content;
    }

    /// <summary>
    ///     模板作者（必填）。
    /// </summary>
    [JsonPropertyName("author")]
    [Description("模板作者")]
    public string Author { get; }

    /// <summary>
    ///     模板简介，用于快速辨识用途（必填）。
    /// </summary>
    [JsonPropertyName("summary")]
    [Description("模板简介")]
    public string Summary { get; }

    /// <summary>
    ///     模板语义化版本（SemVer 2.0.0，必填）。
    /// </summary>
    [JsonPropertyName("version")]
    [Description("语义化版本号，形如 1.0.0 或 1.2.3-beta+001")]
    public string Version { get; }

    /// <summary>
    ///     Prompt 正文内容（分隔符 '---' 之后的全部文本，必填）。
    /// </summary>
    [JsonPropertyName("content")]
    [Description("Prompt 正文内容")]
    public string Content { get; }

    /// <summary>
    ///     工厂方法：集中校验字段合法性，保持不变式。
    /// </summary>
    /// <param name="author">作者</param>
    /// <param name="summary">简介</param>
    /// <param name="version">语义化版本</param>
    /// <param name="content">正文内容</param>
    /// <returns>有效的 <see cref="PromptTemplate" /></returns>
    /// <exception cref="ArgumentException">任一字段为空或版本格式非法时抛出。</exception>
    public static PromptTemplate Create(string author, string summary, string version, string content)
    {
        if (string.IsNullOrWhiteSpace(author))
            throw new ArgumentException("作者不能为空", nameof(author));

        if (string.IsNullOrWhiteSpace(summary))
            throw new ArgumentException("简介不能为空", nameof(summary));

        if (string.IsNullOrWhiteSpace(version))
            throw new ArgumentException("版本不能为空", nameof(version));

        var trimmedVersion = version.Trim();
        if (!SemVerRegex.IsMatch(trimmedVersion))
            throw new ArgumentException($"版本号不符合 SemVer 规范：{version}", nameof(version));

        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("正文内容不能为空", nameof(content));

        return new PromptTemplate(
            author.Trim(),
            summary.Trim(),
            trimmedVersion,
            content);
    }

    /// <summary>
    ///     针对无元数据且无分隔符的纯正文文件，使用默认元数据构建。
    ///     <para>默认：作者 anonymous，简介“未提供简介”，版本 0.0.1。</para>
    /// </summary>
    /// <param name="content">纯文本正文</param>
    /// <returns>带默认元数据的 <see cref="PromptTemplate" /></returns>
    public static PromptTemplate CreateWithDefaults(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("正文内容不能为空", nameof(content));

        return new PromptTemplate(
            DefaultAuthor,
            DefaultSummary,
            DefaultVersion,
            content);
    }
}