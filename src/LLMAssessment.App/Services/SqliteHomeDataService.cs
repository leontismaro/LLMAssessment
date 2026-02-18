using System.Text.Json;
using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.SessionPersistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LLMAssessment.App.Services;

/// <summary>
///     首页数据服务：会话列表读取 SQLite 快照，模板列表读取模板目录。
/// </summary>
public sealed class SqliteHomeDataService : IHomeDataService
{
    private const string DeleteSessionByIdSql = """
                                                DELETE FROM session_snapshots
                                                WHERE session_id = $session_id;
                                                """;

    private const string DeleteAllSessionsSql = """
                                               DELETE FROM session_snapshots;
                                               """;

    private const string SelectAllSessionSummariesSql = """
                                                        SELECT
                                                            s.session_id,
                                                            s.plan_json,
                                                            s.metadata_json,
                                                            COALESCE(a.answered_count, 0) AS answered_count
                                                        FROM session_snapshots s
                                                        LEFT JOIN (
                                                            SELECT session_id, COUNT(*) AS answered_count
                                                            FROM session_answers
                                                            GROUP BY session_id
                                                        ) a ON a.session_id = s.session_id;
                                                        """;

    private const string SelectSessionSummaryByIdSql = """
                                                       SELECT
                                                           s.session_id,
                                                           s.plan_json,
                                                           s.metadata_json,
                                                           COALESCE(a.answered_count, 0) AS answered_count
                                                       FROM session_snapshots s
                                                       LEFT JOIN (
                                                           SELECT session_id, COUNT(*) AS answered_count
                                                           FROM session_answers
                                                           GROUP BY session_id
                                                       ) a ON a.session_id = s.session_id
                                                       WHERE s.session_id = $session_id;
                                                       """;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly IAssessmentCatalog _assessmentCatalog;
    private readonly object _catalogInitSyncRoot = new();
    private readonly string _connectionString;
    private readonly ILogger<SqliteHomeDataService> _logger;
    private bool _catalogReady;

    public SqliteHomeDataService(
        IAssessmentCatalog assessmentCatalog,
        IOptions<TemplateCatalogOptions> options,
        ILogger<SqliteHomeDataService> logger)
    {
        ArgumentNullException.ThrowIfNull(assessmentCatalog);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _assessmentCatalog = assessmentCatalog;
        _logger = logger;

        var databasePath = ResolvePath(options.Value.DatabasePath);
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            ForeignKeys = true,
            Mode = SqliteOpenMode.ReadWriteCreate
        };

        _connectionString = builder.ToString();
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionSummary> GetAllSessions()
    {
        return LoadSessionSummaries();
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionSummary> GetRecentSessions(int take)
    {
        if (take <= 0)
            return Array.Empty<SessionSummary>();

        return LoadSessionSummaries()
            .OrderByDescending(session => session.LastActiveAtUtc)
            .Take(take)
            .ToArray();
    }

    /// <inheritdoc />
    public IReadOnlyList<TemplateSessionGroup> GetSessionGroups()
    {
        return LoadSessionSummaries()
            .GroupBy(session => new { session.TemplateId, session.TemplateName })
            .Select(group => new TemplateSessionGroup(
                group.Key.TemplateId,
                group.Key.TemplateName,
                group.OrderByDescending(session => session.LastActiveAtUtc).ToArray()))
            .OrderByDescending(group => group.Sessions[0].LastActiveAtUtc)
            .ToArray();
    }

    /// <inheritdoc />
    public IReadOnlyList<SystemTemplateEntry> GetSystemTemplates()
    {
        EnsureCatalogReady();
        var summaries = _assessmentCatalog
            .ListSystemTemplateVersionSummariesAsync()
            .GetAwaiter()
            .GetResult();

        return summaries
            .Select(summary => new SystemTemplateEntry(
                summary.AssessmentId,
                summary.DisplayName,
                summary.Description))
            .ToArray();
    }

    /// <inheritdoc />
    public IReadOnlyList<UserTemplateEntry> GetUserTemplates()
    {
        EnsureCatalogReady();
        var summaries = _assessmentCatalog
            .ListUserTemplateVersionSummariesAsync(ResolveOwnerUserId())
            .GetAwaiter()
            .GetResult();

        return summaries
            .OrderByDescending(summary => summary.CreatedAtUtc)
            .Select(summary => new UserTemplateEntry(
                summary.AssessmentId,
                summary.DisplayName,
                summary.Description,
                summary.CreatedAtUtc))
            .ToArray();
    }

    /// <inheritdoc />
    public SessionSummary CreateSessionFromTemplate(
        SystemTemplateEntry template,
        AssessmentConfig config,
        UserProfile profile,
        string? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(profile);

        EnsureCatalogReady();

        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            var persisted = TryLoadSessionSummaryById(sessionId);
            if (persisted is not null)
                return persisted;
        }

        // 启动后极短窗口内若快照尚未可见，返回兜底展示对象，下一次刷新会被持久层结果覆盖。
        var now = DateTimeOffset.UtcNow;
        return new SessionSummary(
            string.IsNullOrWhiteSpace(sessionId) ? $"sess-{now:yyyyMMddHHmmss}" : sessionId,
            template.TemplateId,
            template.DisplayName,
            BuildTitle(template.DisplayName, config.QuestionCount),
            now,
            0);
    }

    /// <inheritdoc />
    public void DeleteSessions(IReadOnlyCollection<string> sessionIds)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        EnsureCatalogReady();

        var ids = sessionIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (ids.Length == 0)
            return;

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = DeleteSessionByIdSql;

        var parameter = command.Parameters.Add("$session_id", SqliteType.Text);
        var affectedRows = 0;
        foreach (var sessionId in ids)
        {
            parameter.Value = sessionId;
            affectedRows += command.ExecuteNonQuery();
        }

        transaction.Commit();
        _logger.LogInformation("批量删除会话完成 Requested={Requested} Affected={Affected}",
            ids.Length,
            affectedRows);
    }

    /// <inheritdoc />
    public void DeleteAllSessions()
    {
        EnsureCatalogReady();

        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = DeleteAllSessionsSql;
        var affectedRows = command.ExecuteNonQuery();
        _logger.LogInformation("清空会话完成 Affected={Affected}", affectedRows);
    }

    private IReadOnlyList<SessionSummary> LoadSessionSummaries()
    {
        EnsureCatalogReady();

        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = SelectAllSessionSummariesSql;

        using var reader = command.ExecuteReader();
        var sessions = new List<SessionSummary>();
        while (reader.Read())
        {
            if (!TryReadSessionSummary(reader, out var summary))
                continue;

            sessions.Add(summary);
        }

        return sessions
            .OrderByDescending(session => session.LastActiveAtUtc)
            .ToArray();
    }

    private SessionSummary? TryLoadSessionSummaryById(string sessionId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = SelectSessionSummaryByIdSql;
        command.Parameters.AddWithValue("$session_id", sessionId);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;

        return TryReadSessionSummary(reader, out var summary) ? summary : null;
    }

    private bool TryReadSessionSummary(SqliteDataReader reader, out SessionSummary summary)
    {
        summary = default!;
        try
        {
            var sessionId = reader.GetString(0);
            var plan = DeserializeRequired<SessionPlan>(reader.GetString(1), "plan_json", sessionId);
            var metadata = DeserializeRequired<SessionMetadataSnapshot>(reader.GetString(2), "metadata_json", sessionId);
            var answeredCount = Convert.ToInt32(reader.GetInt64(3));

            var templateId = plan.TemplateDefinition.Id;
            var templateName = string.IsNullOrWhiteSpace(plan.TemplateDefinition.Title)
                ? templateId
                : plan.TemplateDefinition.Title;
            var title = BuildTitle(templateName, plan.Config.QuestionCount);

            summary = new SessionSummary(
                sessionId,
                templateId,
                templateName,
                title,
                metadata.LastActiveAtUtc,
                answeredCount);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取会话摘要失败，已跳过一条记录。");
            return false;
        }
    }

    private void EnsureCatalogReady()
    {
        if (_catalogReady)
            return;

        lock (_catalogInitSyncRoot)
        {
            if (_catalogReady)
                return;

            _assessmentCatalog.EnsureSchemaAsync().GetAwaiter().GetResult();
            _assessmentCatalog.SeedSystemTemplatesAsync().GetAwaiter().GetResult();
            _catalogReady = true;
        }
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static string BuildTitle(string templateName, int questionCount)
    {
        if (questionCount <= 0)
            return templateName;

        return $"{templateName} · {questionCount}题";
    }

    private static T DeserializeRequired<T>(string json, string field, string sessionId)
    {
        var result = JsonSerializer.Deserialize<T>(json, JsonOptions);
        return result ?? throw new FormatException($"字段 {field} 反序列化失败。SessionId={sessionId}");
    }

    private static string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("路径不能为空。", nameof(path));

        return Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
    }

    private static string ResolveOwnerUserId()
    {
        var candidate = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(candidate))
            return candidate.Trim();

        return "local-user";
    }
}
