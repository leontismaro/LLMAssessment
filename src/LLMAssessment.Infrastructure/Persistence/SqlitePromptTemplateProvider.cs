using System.Collections.Concurrent;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Infrastructure.Persistence;

/// <summary>
///     基于 SQLite 的 Prompt 模板提供者。
/// </summary>
public sealed class SqlitePromptTemplateProvider : IPromptTemplateProvider
{
    private readonly ConcurrentDictionary<string, PromptTemplate> _cache = new(StringComparer.Ordinal);
    private readonly string _connectionString;
    private readonly PromptTemplateParser _parser;

    public SqlitePromptTemplateProvider(
        PromptTemplateParser parser,
        IOptions<TemplateCatalogOptions> options)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(options);

        _parser = parser;

        var resolvedPath = ResolvePath(options.Value.DatabasePath);
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = resolvedPath,
            ForeignKeys = true,
            Mode = SqliteOpenMode.ReadWriteCreate
        };
        _connectionString = builder.ToString();
    }

    /// <inheritdoc />
    public PromptTemplate GetTemplate(string promptKey, string? version = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(promptKey);

        var cacheKey = version is null
            ? $"key:{promptKey}"
            : $"key:{promptKey}:ver:{version}";

        if (_cache.TryGetValue(cacheKey, out var template))
            return template;

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        if (string.IsNullOrWhiteSpace(version))
        {
            command.CommandText = """
                                  SELECT content
                                  FROM prompt_versions
                                  WHERE prompt_key = $prompt_key
                                  ORDER BY created_at_utc DESC, prompt_version_id DESC
                                  LIMIT 1;
                                  """;
            command.Parameters.AddWithValue("$prompt_key", promptKey);
        }
        else
        {
            command.CommandText = """
                                  SELECT content
                                  FROM prompt_versions
                                  WHERE prompt_key = $prompt_key AND version = $version
                                  LIMIT 1;
                                  """;
            command.Parameters.AddWithValue("$prompt_key", promptKey);
            command.Parameters.AddWithValue("$version", version);
        }

        var content = command.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(content))
            throw new KeyNotFoundException(
                version is null
                    ? $"未找到 Prompt：promptKey={promptKey}"
                    : $"未找到 Prompt：promptKey={promptKey}, version={version}");

        template = _parser.ParseText(content);
        _cache[cacheKey] = template;
        return template;
    }

    /// <inheritdoc />
    public PromptTemplate GetTemplateByVersionId(long promptVersionId)
    {
        if (promptVersionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(promptVersionId), "promptVersionId 必须为正整数。");

        var cacheKey = $"id:{promptVersionId}";
        if (_cache.TryGetValue(cacheKey, out var template))
            return template;

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT content
                              FROM prompt_versions
                              WHERE prompt_version_id = $prompt_version_id
                              LIMIT 1;
                              """;
        command.Parameters.AddWithValue("$prompt_version_id", promptVersionId);

        var content = command.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(content))
            throw new KeyNotFoundException($"未找到 PromptVersionId={promptVersionId} 的模板。");

        template = _parser.ParseText(content);
        _cache[cacheKey] = template;
        return template;
    }

    private static string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("路径不能为空。", nameof(path));

        return Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
    }
}