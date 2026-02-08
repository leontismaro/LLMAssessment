using System.Data;
using System.Text.Json;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.SessionPersistence;
using LLMAssessment.Core.Models.SessionRuntime;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Infrastructure.Persistence;

/// <summary>
///     基于 SQLite 的会话状态存储。
/// </summary>
public sealed class SqliteSessionStore : ISessionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly string _connectionString;

    private readonly ILogger<SqliteSessionStore> _logger;

    public SqliteSessionStore(
        IOptions<TemplateCatalogOptions> options,
        ILogger<SqliteSessionStore> logger)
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

        const string createSessionSnapshotsTable = """
                                                   CREATE TABLE IF NOT EXISTS session_snapshots (
                                                       session_id TEXT PRIMARY KEY,
                                                       schema_version INTEGER NOT NULL,
                                                       status INTEGER NOT NULL,
                                                       assessment_version_id INTEGER NULL,
                                                       plan_json TEXT NOT NULL,
                                                       options_json TEXT NOT NULL,
                                                       metadata_json TEXT NOT NULL,
                                                       current_question_json TEXT NULL,
                                                       current_presented_at_utc TEXT NULL,
                                                       issued_question_sequence INTEGER NOT NULL DEFAULT 0,
                                                       updated_at_utc TEXT NOT NULL
                                                   );
                                                   """;

        const string createSessionAnswersTable = """
                                                 CREATE TABLE IF NOT EXISTS session_answers (
                                                     session_id TEXT NOT NULL,
                                                     answer_record_id INTEGER NOT NULL,
                                                     question_id TEXT NOT NULL,
                                                     question_json TEXT NOT NULL,
                                                     answer_json TEXT NOT NULL,
                                                     presented_at_utc TEXT NOT NULL,
                                                     answered_at_utc TEXT NOT NULL,
                                                     elapsed_ms INTEGER NOT NULL,
                                                     scoring_status INTEGER NOT NULL,
                                                     feedback TEXT NULL,
                                                     score_delta_json TEXT NULL,
                                                     PRIMARY KEY (session_id, answer_record_id),
                                                     UNIQUE (session_id, question_id),
                                                     FOREIGN KEY (session_id) REFERENCES session_snapshots(session_id) ON DELETE CASCADE
                                                 );
                                                 """;

        const string createIndex = """
                                   CREATE INDEX IF NOT EXISTS idx_session_answers_session_id ON session_answers(session_id);
                                   """;

        await ExecuteNonQueryAsync(connection, null, createSessionSnapshotsTable, ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, null, createSessionAnswersTable, ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, null, createIndex, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SaveAsync(SessionSnapshot snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshot.SessionId);

        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        var planJson = JsonSerializer.Serialize(snapshot.Plan, JsonOptions);
        var optionsJson = JsonSerializer.Serialize(snapshot.Options, JsonOptions);
        var metadataJson = JsonSerializer.Serialize(snapshot.Metadata, JsonOptions);
        var currentQuestionJson = snapshot.CurrentQuestion is null
            ? null
            : JsonSerializer.Serialize(snapshot.CurrentQuestion, JsonOptions);
        var currentPresentedAtUtc = snapshot.CurrentPresentedAtUtc?.ToString("O");

        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct)
                .ConfigureAwait(false);

        const string upsertSnapshotSql = """
                                         INSERT INTO session_snapshots (
                                             session_id,
                                             schema_version,
                                             status,
                                             assessment_version_id,
                                             plan_json,
                                             options_json,
                                             metadata_json,
                                             current_question_json,
                                             current_presented_at_utc,
                                             issued_question_sequence,
                                             updated_at_utc
                                         )
                                         VALUES (
                                             $session_id,
                                             $schema_version,
                                             $status,
                                             $assessment_version_id,
                                             $plan_json,
                                             $options_json,
                                             $metadata_json,
                                             $current_question_json,
                                             $current_presented_at_utc,
                                             $issued_question_sequence,
                                             $updated_at_utc
                                         )
                                         ON CONFLICT(session_id) DO UPDATE SET
                                             schema_version = excluded.schema_version,
                                             status = excluded.status,
                                             assessment_version_id = excluded.assessment_version_id,
                                             plan_json = excluded.plan_json,
                                             options_json = excluded.options_json,
                                             metadata_json = excluded.metadata_json,
                                             current_question_json = excluded.current_question_json,
                                             current_presented_at_utc = excluded.current_presented_at_utc,
                                             issued_question_sequence = excluded.issued_question_sequence,
                                             updated_at_utc = excluded.updated_at_utc;
                                         """;

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = upsertSnapshotSql;
            command.Parameters.AddWithValue("$session_id", snapshot.SessionId);
            command.Parameters.AddWithValue("$schema_version", snapshot.SchemaVersion);
            command.Parameters.AddWithValue("$status", (int)snapshot.Status);
            command.Parameters.AddWithValue("$assessment_version_id",
                (object?)snapshot.Plan.AssessmentVersionId ?? DBNull.Value);
            command.Parameters.AddWithValue("$plan_json", planJson);
            command.Parameters.AddWithValue("$options_json", optionsJson);
            command.Parameters.AddWithValue("$metadata_json", metadataJson);
            command.Parameters.AddWithValue("$current_question_json", (object?)currentQuestionJson ?? DBNull.Value);
            command.Parameters.AddWithValue("$current_presented_at_utc",
                (object?)currentPresentedAtUtc ?? DBNull.Value);
            command.Parameters.AddWithValue("$issued_question_sequence", snapshot.IssuedQuestionSequence);
            command.Parameters.AddWithValue("$updated_at_utc", snapshot.SavedAtUtc.ToString("O"));
            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        const string deleteAnswersSql = """
                                        DELETE FROM session_answers
                                        WHERE session_id = $session_id;
                                        """;

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = deleteAnswersSql;
            command.Parameters.AddWithValue("$session_id", snapshot.SessionId);
            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        const string insertAnswerSql = """
                                       INSERT INTO session_answers (
                                           session_id,
                                           answer_record_id,
                                           question_id,
                                           question_json,
                                           answer_json,
                                           presented_at_utc,
                                           answered_at_utc,
                                           elapsed_ms,
                                           scoring_status,
                                           feedback,
                                           score_delta_json
                                       )
                                       VALUES (
                                           $session_id,
                                           $answer_record_id,
                                           $question_id,
                                           $question_json,
                                           $answer_json,
                                           $presented_at_utc,
                                           $answered_at_utc,
                                           $elapsed_ms,
                                           $scoring_status,
                                           $feedback,
                                           $score_delta_json
                                       );
                                       """;

        foreach (var answer in snapshot.Answers)
        {
            var questionJson = JsonSerializer.Serialize(answer.Question, JsonOptions);
            var answerJson = JsonSerializer.Serialize(answer.Answer, JsonOptions);
            var scoreDeltaJson = answer.ScoreDelta is null
                ? null
                : JsonSerializer.Serialize(answer.ScoreDelta, JsonOptions);

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = insertAnswerSql;
            command.Parameters.AddWithValue("$session_id", snapshot.SessionId);
            command.Parameters.AddWithValue("$answer_record_id", answer.AnswerRecordId);
            command.Parameters.AddWithValue("$question_id", answer.Question.Id);
            command.Parameters.AddWithValue("$question_json", questionJson);
            command.Parameters.AddWithValue("$answer_json", answerJson);
            command.Parameters.AddWithValue("$presented_at_utc", answer.PresentedAtUtc.ToString("O"));
            command.Parameters.AddWithValue("$answered_at_utc", answer.AnsweredAtUtc.ToString("O"));
            command.Parameters.AddWithValue("$elapsed_ms", answer.ElapsedMs);
            command.Parameters.AddWithValue("$scoring_status", (int)answer.ScoringStatus);
            command.Parameters.AddWithValue("$feedback", (object?)answer.Feedback ?? DBNull.Value);
            command.Parameters.AddWithValue("$score_delta_json", (object?)scoreDeltaJson ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SessionSnapshot?> LoadAsync(string sessionId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        const string selectSnapshotSql = """
                                         SELECT
                                             schema_version,
                                             status,
                                             plan_json,
                                             options_json,
                                             metadata_json,
                                             current_question_json,
                                             current_presented_at_utc,
                                             issued_question_sequence,
                                             updated_at_utc
                                         FROM session_snapshots
                                         WHERE session_id = $session_id;
                                         """;

        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);

        int schemaVersion;
        SessionState status;
        SessionPlan plan;
        SessionOptions options;
        SessionMetadataSnapshot metadata;
        Question? currentQuestion;
        DateTimeOffset? currentPresentedAtUtc;
        int issuedQuestionSequence;
        DateTimeOffset savedAtUtc;

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = selectSnapshotSql;
            command.Parameters.AddWithValue("$session_id", sessionId);

            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                return null;

            schemaVersion = reader.GetInt32(0);
            status = (SessionState)reader.GetInt32(1);
            plan = DeserializeRequired<SessionPlan>(reader.GetString(2), "plan_json");
            options = DeserializeRequired<SessionOptions>(reader.GetString(3), "options_json");
            metadata = DeserializeRequired<SessionMetadataSnapshot>(reader.GetString(4), "metadata_json");
            currentQuestion = reader.IsDBNull(5)
                ? null
                : DeserializeRequired<Question>(reader.GetString(5), "current_question_json");
            currentPresentedAtUtc = reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6));
            issuedQuestionSequence = reader.GetInt32(7);
            savedAtUtc = DateTimeOffset.Parse(reader.GetString(8));
        }

        const string selectAnswersSql = """
                                        SELECT
                                            answer_record_id,
                                            question_json,
                                            answer_json,
                                            presented_at_utc,
                                            answered_at_utc,
                                            elapsed_ms,
                                            scoring_status,
                                            feedback,
                                            score_delta_json
                                        FROM session_answers
                                        WHERE session_id = $session_id
                                        ORDER BY answer_record_id ASC;
                                        """;

        var answers = new List<SessionAnswerSnapshot>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = selectAnswersSql;
            command.Parameters.AddWithValue("$session_id", sessionId);

            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var answerRecordId = reader.GetInt64(0);
                var question = DeserializeRequired<Question>(reader.GetString(1), "question_json");
                var answer = DeserializeRequired<UserAnswer>(reader.GetString(2), "answer_json");
                var presentedAtUtc = DateTimeOffset.Parse(reader.GetString(3));
                var answeredAtUtc = DateTimeOffset.Parse(reader.GetString(4));
                var elapsedMs = reader.GetInt64(5);
                var scoringStatus = (AnswerScoringStatus)reader.GetInt32(6);
                var feedback = reader.IsDBNull(7) ? null : reader.GetString(7);

                IReadOnlyDictionary<string, double>? scoreDelta = null;
                if (!reader.IsDBNull(8))
                    scoreDelta =
                        DeserializeRequired<Dictionary<string, double>>(reader.GetString(8), "score_delta_json");

                answers.Add(new SessionAnswerSnapshot(
                    answerRecordId,
                    question,
                    answer,
                    presentedAtUtc,
                    answeredAtUtc,
                    elapsedMs,
                    scoringStatus,
                    feedback,
                    scoreDelta));
            }
        }

        // 向后兼容：若历史快照中没有 AssessmentVersionId，则按 session_snapshots 列补齐。
        if (plan.AssessmentVersionId is null)
        {
            const string selectAssessmentVersionIdSql = """
                                                        SELECT assessment_version_id
                                                        FROM session_snapshots
                                                        WHERE session_id = $session_id;
                                                        """;
            await using var command = connection.CreateCommand();
            command.CommandText = selectAssessmentVersionIdSql;
            command.Parameters.AddWithValue("$session_id", sessionId);
            var value = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
            if (value is not null and not DBNull)
                plan = plan with { AssessmentVersionId = Convert.ToInt64(value) };
        }

        return new SessionSnapshot(
            schemaVersion,
            sessionId,
            status,
            plan,
            options,
            metadata,
            currentQuestion,
            currentPresentedAtUtc,
            issuedQuestionSequence,
            answers,
            savedAtUtc);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string sessionId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        const string sql = """
                           DELETE FROM session_snapshots
                           WHERE session_id = $session_id;
                           """;

        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$session_id", sessionId);
        var affected = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        _logger.LogInformation("删除会话快照 SessionId={SessionId} AffectedRows={AffectedRows}", sessionId, affected);
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        return connection;
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static T DeserializeRequired<T>(string json, string field)
    {
        var result = JsonSerializer.Deserialize<T>(json, JsonOptions);
        return result ?? throw new FormatException($"字段 {field} 反序列化失败。");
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