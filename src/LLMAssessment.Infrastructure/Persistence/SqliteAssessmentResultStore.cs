using System.Text.Json;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.SessionResults;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Infrastructure.Persistence;

/// <summary>
///     基于 SQLite 的会话结果存储。
/// </summary>
public sealed class SqliteAssessmentResultStore : IAssessmentResultStore
{
    private const string CreateSessionResultsTableSql = """
                                                         CREATE TABLE IF NOT EXISTS session_results (
                                                             session_id TEXT PRIMARY KEY,
                                                             schema_version INTEGER NOT NULL,
                                                             source TEXT NOT NULL,
                                                             result_json TEXT NOT NULL,
                                                             generated_at_utc TEXT NOT NULL,
                                                             updated_at_utc TEXT NOT NULL,
                                                             FOREIGN KEY (session_id) REFERENCES session_snapshots(session_id) ON DELETE CASCADE
                                                         );
                                                         """;

    private const string CreateSessionResultsIndexesSql = """
                                                           CREATE INDEX IF NOT EXISTS idx_session_results_updated_at_utc
                                                               ON session_results(updated_at_utc);
                                                           """;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly string _connectionString;
    private readonly ILogger<SqliteAssessmentResultStore> _logger;

    public SqliteAssessmentResultStore(
        IOptions<TemplateCatalogOptions> options,
        ILogger<SqliteAssessmentResultStore> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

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
    public async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, CreateSessionResultsTableSql, ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, CreateSessionResultsIndexesSql, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SessionAssessmentResult?> LoadAsync(string sessionId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        const string sql = """
                           SELECT result_json
                           FROM session_results
                           WHERE session_id = $session_id;
                           """;

        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$session_id", sessionId);

        var value = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
        if (value is null || value is DBNull)
            return null;

        var json = Convert.ToString(value);
        if (string.IsNullOrWhiteSpace(json))
            return null;

        var result = JsonSerializer.Deserialize<SessionAssessmentResult>(json, JsonOptions);
        return result;
    }

    /// <inheritdoc />
    public async Task SaveAsync(SessionAssessmentResult result, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(result.SessionId);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        const string sql = """
                           INSERT INTO session_results (
                               session_id,
                               schema_version,
                               source,
                               result_json,
                               generated_at_utc,
                               updated_at_utc
                           )
                           VALUES (
                               $session_id,
                               $schema_version,
                               $source,
                               $result_json,
                               $generated_at_utc,
                               $updated_at_utc
                           )
                           ON CONFLICT(session_id) DO UPDATE SET
                               schema_version = excluded.schema_version,
                               source = excluded.source,
                               result_json = excluded.result_json,
                               generated_at_utc = excluded.generated_at_utc,
                               updated_at_utc = excluded.updated_at_utc;
                           """;

        var nowUtc = DateTimeOffset.UtcNow;
        var json = JsonSerializer.Serialize(result, JsonOptions);

        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$session_id", result.SessionId);
        command.Parameters.AddWithValue("$schema_version", result.SchemaVersion);
        command.Parameters.AddWithValue("$source", result.Source);
        command.Parameters.AddWithValue("$result_json", json);
        command.Parameters.AddWithValue("$generated_at_utc", result.GeneratedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated_at_utc", nowUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string sessionId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        const string sql = """
                           DELETE FROM session_results
                           WHERE session_id = $session_id;
                           """;

        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$session_id", sessionId);
        var affected = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        _logger.LogInformation("删除会话结果 SessionId={SessionId} AffectedRows={AffectedRows}", sessionId, affected);
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        return connection;
    }

    private static async Task ExecuteNonQueryAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
