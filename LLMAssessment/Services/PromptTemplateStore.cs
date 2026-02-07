using System.Collections.Concurrent;
using System.Threading;
using LLMAssessment.Abstractions;
using LLMAssessment.Models;
using LLMAssessment.Models.Configuration;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Services;

/// <summary>
///     Prompt 模板存储：按需加载模板并进行内存缓存。
/// </summary>
public sealed class PromptTemplateStore : IPromptTemplateProvider
{
    private readonly PromptTemplateOptions _options;
    private readonly PromptTemplateParser _parser;
    private readonly ConcurrentDictionary<string, Lazy<PromptTemplate>> _cache = new(StringComparer.Ordinal);

    public PromptTemplateStore(
        PromptTemplateParser parser,
        IOptions<PromptTemplateOptions> options)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(options);

        _parser = parser;
        _options = options.Value;
    }

    /// <inheritdoc />
    public PromptTemplate GetTemplate(string promptKey, string? version = null)
    {
        if (string.IsNullOrWhiteSpace(promptKey))
            throw new ArgumentException("PromptKey 不能为空。", nameof(promptKey));

        if (!string.IsNullOrWhiteSpace(version))
            throw new NotSupportedException("文件模板提供者不支持按版本号查询，请改用 SQLite 模板提供者。");

        var templatePath = ResolveTemplatePath(promptKey);
        if (!File.Exists(templatePath))
            throw new FileNotFoundException($"未找到 Prompt 模板文件: {templatePath}", templatePath);

        var lazyTemplate = _cache.GetOrAdd(
            templatePath,
            path => new Lazy<PromptTemplate>(
                () => _parser.ParseFile(path),
                LazyThreadSafetyMode.ExecutionAndPublication));

        return lazyTemplate.Value;
    }

    /// <inheritdoc />
    public PromptTemplate GetTemplateByVersionId(long promptVersionId)
    {
        throw new NotSupportedException("文件模板提供者不支持按主键查询，请改用 SQLite 模板提供者。");
    }

    /// <summary>
    ///     解析模板路径（支持绝对/相对路径）。
    /// </summary>
    private string ResolveTemplatePath(string promptKey)
    {
        if (Path.IsPathRooted(promptKey))
            return promptKey;

        var root = _options.TemplateDirectory;
        var baseDir = Path.IsPathRooted(root)
            ? root
            : Path.Combine(AppContext.BaseDirectory, root);

        return Path.Combine(baseDir, promptKey);
    }
}
