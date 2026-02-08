namespace LLMAssessment.Infrastructure.Persistence;

public sealed partial class SqliteAssessmentCatalog
{
    /// <inheritdoc />
    public async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);

        // 使用 WAL 减少写阻塞，适合单机多并发读写场景。
        await ExecuteNonQueryAsync(connection, null, EnableWalSql, ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, null, CreatePromptVersionsTableSql, ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, null, CreateAssessmentDefinitionsTableSql, ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, null, CreateAssessmentVersionsTableSql, ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, null, CreateSessionSnapshotsTableSql, ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, null, CreateSessionAnswersTableSql, ct).ConfigureAwait(false);
        await ExecuteNonQueryAsync(connection, null, CreateIndexesSql, ct).ConfigureAwait(false);
    }
}