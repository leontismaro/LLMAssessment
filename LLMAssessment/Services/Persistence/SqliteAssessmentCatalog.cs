using System.Data;
using System.Text.Json;
using LLMAssessment.Abstractions;
using LLMAssessment.Models;
using LLMAssessment.Models.Configuration;
using LLMAssessment.Models.TemplateCatalog;
using LLMAssessment.Utilities;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Services.Persistence;

/// <summary>
///     基于 SQLite 的测评模板目录实现。
/// </summary>
public sealed partial class SqliteAssessmentCatalog : IAssessmentCatalog
{
    // 目录 JSON 固定无缩进，减少跨环境序列化差异。
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly ILogger<SqliteAssessmentCatalog> _logger;
    private readonly TemplateCatalogOptions _options;
    private readonly string _resolvedDatabasePath;
    private readonly string _connectionString;

    public SqliteAssessmentCatalog(
        IOptions<TemplateCatalogOptions> options,
        ILogger<SqliteAssessmentCatalog> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options.Value;
        _logger = logger;

        // 统一在构造时解析数据库绝对路径，后续方法不重复做路径判断。
        _resolvedDatabasePath = ResolvePath(_options.DatabasePath);
        var databaseDirectory = Path.GetDirectoryName(_resolvedDatabasePath);
        if (!string.IsNullOrWhiteSpace(databaseDirectory))
            Directory.CreateDirectory(databaseDirectory);

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _resolvedDatabasePath,
            ForeignKeys = true,
            Mode = SqliteOpenMode.ReadWriteCreate
        };
        _connectionString = builder.ToString();
    }

    /// <inheritdoc />
    public async Task SeedSystemTemplatesAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        var templateDirectory = ResolvePath(_options.SystemTemplateDirectory);
        if (!Directory.Exists(templateDirectory))
            throw new DirectoryNotFoundException($"系统模板目录不存在: {templateDirectory}");

        var promptDirectory = ResolvePath(_options.PromptDirectory);
        if (!Directory.Exists(promptDirectory))
            throw new DirectoryNotFoundException($"Prompt 目录不存在: {promptDirectory}");

        var files = Directory
            .EnumerateFiles(templateDirectory, "*.assessment.json", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        if (files.Count == 0)
        {
            _logger.LogWarning("系统模板目录为空，跳过导入。目录={Directory}", templateDirectory);
            return;
        }

        // 逐文件导入，导入逻辑内部会做 checksum 冲突保护。
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();

            var text = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
            var seed = JsonSerializer.Deserialize<SystemAssessmentSeedDocument>(text, JsonOptions)
                       ?? throw new FormatException($"模板文件解析失败: {file}");

            ValidateSystemSeed(seed, file);

            var promptFilePath = Path.Combine(promptDirectory, seed.PromptFile);
            if (!File.Exists(promptFilePath))
                throw new FileNotFoundException($"系统模板指定的 Prompt 文件不存在: {promptFilePath}", promptFilePath);

            var promptContent = await File.ReadAllTextAsync(promptFilePath, ct).ConfigureAwait(false);

            await UpsertAssessmentVersionAsync(
                    ownerType: "system",
                    ownerUserId: null,
                    assessmentId: seed.AssessmentId,
                    displayName: seed.DisplayName,
                    assessmentVersion: seed.Version,
                    assessment: seed.Assessment,
                    promptKey: seed.PromptKey,
                    promptVersion: seed.PromptVersion,
                    promptContent: promptContent,
                    isPublished: seed.IsPublished,
                    isSystemPrompt: true,
                    ct)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task<long> CreateUserAssessmentVersionAsync(
        CreateUserAssessmentVersionRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return UpsertAssessmentVersionAsync(
            ownerType: "user",
            ownerUserId: request.OwnerUserId,
            assessmentId: request.AssessmentId,
            displayName: request.DisplayName,
            assessmentVersion: request.Version,
            assessment: request.Assessment,
            promptKey: request.PromptKey,
            promptVersion: request.PromptVersion,
            promptContent: request.PromptContent,
            isPublished: request.IsPublished,
            isSystemPrompt: false,
            ct);
    }

    /// <inheritdoc />
    public async Task<AssessmentVersionDescriptor?> GetAssessmentVersionAsync(
        long assessmentVersionId,
        CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = GetAssessmentVersionByIdSql;
        command.Parameters.AddWithValue("$assessment_version_id", assessmentVersionId);

        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await ReadDescriptorAsync(reader, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AssessmentVersionDescriptor?> GetAssessmentVersionAsync(
        string assessmentId,
        string version,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assessmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = GetAssessmentVersionByBusinessVersionSql;
        command.Parameters.AddWithValue("$assessment_id", assessmentId);
        command.Parameters.AddWithValue("$version", version);

        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await ReadDescriptorAsync(reader, ct).ConfigureAwait(false);
    }

    private async Task<long> UpsertAssessmentVersionAsync(
        string ownerType,
        string? ownerUserId,
        string assessmentId,
        string displayName,
        string assessmentVersion,
        Assessment assessment,
        string promptKey,
        string promptVersion,
        string promptContent,
        bool isPublished,
        bool isSystemPrompt,
        CancellationToken ct)
    {
        ValidateTemplateIdentity(ownerType, ownerUserId, assessmentId, displayName, assessmentVersion, promptKey, promptVersion);
        ArgumentNullException.ThrowIfNull(assessment);
        ArgumentException.ThrowIfNullOrWhiteSpace(promptContent);

        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        var nowUtc = DateTimeOffset.UtcNow;
        var normalizedPromptContent = ChecksumUtil.NormalizeText(promptContent);
        var promptChecksum = ChecksumUtil.ComputeSha256Hex(normalizedPromptContent);

        var normalizedAssessmentJson = ChecksumUtil.NormalizeText(JsonSerializer.Serialize(assessment, JsonOptions));
        var assessmentChecksumInput = $"{normalizedAssessmentJson}\n#promptKey={promptKey}\n#promptVersion={promptVersion}";
        var assessmentChecksum = ChecksumUtil.ComputeSha256Hex(assessmentChecksumInput);

        // 三段式事务：prompt -> definition -> version，确保引用完整。
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);

        var promptVersionId = await UpsertPromptVersionAsync(
                connection,
                transaction,
                promptKey,
                promptVersion,
                normalizedPromptContent,
                promptChecksum,
                isSystemPrompt,
                nowUtc,
                ct)
            .ConfigureAwait(false);

        await UpsertAssessmentDefinitionAsync(
                connection,
                transaction,
                assessmentId,
                ownerType,
                ownerUserId,
                displayName,
                nowUtc,
                ct)
            .ConfigureAwait(false);

        var assessmentVersionId = await UpsertAssessmentVersionRowAsync(
                connection,
                transaction,
                assessmentId,
                assessmentVersion,
                normalizedAssessmentJson,
                promptVersionId,
                assessmentChecksum,
                isPublished,
                nowUtc,
                ct)
            .ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return assessmentVersionId;
    }

    private static void ValidateSystemSeed(SystemAssessmentSeedDocument seed, string filePath)
    {
        if (seed.Assessment is null)
            throw new FormatException($"模板文件缺少 assessment 节点: {filePath}");

        if (!string.Equals(seed.Assessment.Id, seed.AssessmentId, StringComparison.Ordinal))
            throw new FormatException(
                $"模板文件 AssessmentId 与 assessment.id 不一致: {filePath} | {seed.AssessmentId} != {seed.Assessment.Id}");

        if (!string.Equals(seed.Assessment.PromptKey, seed.PromptKey, StringComparison.Ordinal))
            throw new FormatException(
                $"模板文件 PromptKey 与 assessment.prompt_key 不一致: {filePath} | {seed.PromptKey} != {seed.Assessment.PromptKey}");
    }

    private static void ValidateTemplateIdentity(
        string ownerType,
        string? ownerUserId,
        string assessmentId,
        string displayName,
        string assessmentVersion,
        string promptKey,
        string promptVersion)
    {
        if (ownerType is not ("system" or "user"))
            throw new ArgumentException("ownerType 仅支持 system/user。", nameof(ownerType));

        ArgumentException.ThrowIfNullOrWhiteSpace(assessmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(assessmentVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(promptKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(promptVersion);

        if (ownerType == "user")
            ArgumentException.ThrowIfNullOrWhiteSpace(ownerUserId);
    }

    private async Task<long> UpsertPromptVersionAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string promptKey,
        string promptVersion,
        string promptContent,
        string promptChecksum,
        bool isSystemPrompt,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        await using (var selectCommand = connection.CreateCommand())
        {
            selectCommand.Transaction = transaction;
            selectCommand.CommandText = SelectPromptVersionSql;
            selectCommand.Parameters.AddWithValue("$prompt_key", promptKey);
            selectCommand.Parameters.AddWithValue("$version", promptVersion);

            await using var reader = await selectCommand.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var existingId = reader.GetInt64(0);
                var existingChecksum = reader.GetString(1);
                if (string.Equals(existingChecksum, promptChecksum, StringComparison.OrdinalIgnoreCase))
                    return existingId;

                // 同版本内容变更直接拒绝，强制走新版本号。
                throw new InvalidOperationException(
                    $"Prompt 版本冲突：prompt_key={promptKey}, version={promptVersion} checksum 不一致。请提升版本号。");
            }
        }

        await using var insertCommand = connection.CreateCommand();
        insertCommand.Transaction = transaction;
        insertCommand.CommandText = InsertPromptVersionSql;
        insertCommand.Parameters.AddWithValue("$prompt_key", promptKey);
        insertCommand.Parameters.AddWithValue("$version", promptVersion);
        insertCommand.Parameters.AddWithValue("$content", promptContent);
        insertCommand.Parameters.AddWithValue("$checksum", promptChecksum);
        insertCommand.Parameters.AddWithValue("$is_system", isSystemPrompt ? 1 : 0);
        insertCommand.Parameters.AddWithValue("$created_at_utc", nowUtc.ToString("O"));

        var scalar = await insertCommand.ExecuteScalarAsync(ct).ConfigureAwait(false);
        if (scalar is null || scalar == DBNull.Value)
            throw new InvalidOperationException("写入 prompt_versions 后未返回自增主键。");
        return Convert.ToInt64(scalar);
    }

    private static async Task UpsertAssessmentDefinitionAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string assessmentId,
        string ownerType,
        string? ownerUserId,
        string displayName,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        await using (var selectCommand = connection.CreateCommand())
        {
            selectCommand.Transaction = transaction;
            selectCommand.CommandText = SelectAssessmentDefinitionOwnerSql;
            selectCommand.Parameters.AddWithValue("$assessment_id", assessmentId);

            await using var reader = await selectCommand.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var existingOwnerType = reader.GetString(0);
                var existingOwnerUserId = reader.IsDBNull(1) ? null : reader.GetString(1);
                // 防止同一 assessment_id 在 system/user 间串用。
                if (!string.Equals(existingOwnerType, ownerType, StringComparison.Ordinal) ||
                    !string.Equals(existingOwnerUserId, ownerUserId, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"assessment_id={assessmentId} 的所有者信息与现存数据不一致，不能跨所有者复用同一业务 ID。");

                await using var updateCommand = connection.CreateCommand();
                updateCommand.Transaction = transaction;
                updateCommand.CommandText = UpdateAssessmentDefinitionDisplayNameSql;
                updateCommand.Parameters.AddWithValue("$display_name", displayName);
                updateCommand.Parameters.AddWithValue("$assessment_id", assessmentId);
                await updateCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                return;
            }
        }

        await using var insertCommand = connection.CreateCommand();
        insertCommand.Transaction = transaction;
        insertCommand.CommandText = InsertAssessmentDefinitionSql;
        insertCommand.Parameters.AddWithValue("$assessment_id", assessmentId);
        insertCommand.Parameters.AddWithValue("$owner_type", ownerType);
        insertCommand.Parameters.AddWithValue("$owner_user_id", (object?)ownerUserId ?? DBNull.Value);
        insertCommand.Parameters.AddWithValue("$display_name", displayName);
        insertCommand.Parameters.AddWithValue("$created_at_utc", nowUtc.ToString("O"));
        await insertCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<long> UpsertAssessmentVersionRowAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string assessmentId,
        string assessmentVersion,
        string assessmentJson,
        long promptVersionId,
        string assessmentChecksum,
        bool isPublished,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        await using (var selectCommand = connection.CreateCommand())
        {
            selectCommand.Transaction = transaction;
            selectCommand.CommandText = SelectAssessmentVersionSql;
            selectCommand.Parameters.AddWithValue("$assessment_id", assessmentId);
            selectCommand.Parameters.AddWithValue("$version", assessmentVersion);

            await using var reader = await selectCommand.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var existingId = reader.GetInt64(0);
                var existingChecksum = reader.GetString(1);
                if (string.Equals(existingChecksum, assessmentChecksum, StringComparison.OrdinalIgnoreCase))
                    return existingId;

                // 版本冲突不覆盖，避免历史会话引用语义漂移。
                throw new InvalidOperationException(
                    $"Assessment 版本冲突：assessment_id={assessmentId}, version={assessmentVersion} checksum 不一致。请提升版本号。");
            }
        }

        await using var insertCommand = connection.CreateCommand();
        insertCommand.Transaction = transaction;
        insertCommand.CommandText = InsertAssessmentVersionSql;
        insertCommand.Parameters.AddWithValue("$assessment_id", assessmentId);
        insertCommand.Parameters.AddWithValue("$version", assessmentVersion);
        insertCommand.Parameters.AddWithValue("$assessment_json", assessmentJson);
        insertCommand.Parameters.AddWithValue("$prompt_version_id", promptVersionId);
        insertCommand.Parameters.AddWithValue("$checksum", assessmentChecksum);
        insertCommand.Parameters.AddWithValue("$is_published", isPublished ? 1 : 0);
        insertCommand.Parameters.AddWithValue("$created_at_utc", nowUtc.ToString("O"));

        var scalar = await insertCommand.ExecuteScalarAsync(ct).ConfigureAwait(false);
        if (scalar is null || scalar == DBNull.Value)
            throw new InvalidOperationException("写入 assessment_versions 后未返回自增主键。");
        return Convert.ToInt64(scalar);
    }

    private static async Task<AssessmentVersionDescriptor?> ReadDescriptorAsync(
        SqliteDataReader reader,
        CancellationToken ct)
    {
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            return null;

        var assessmentJson = reader.GetString(6);
        var assessment = JsonSerializer.Deserialize<Assessment>(assessmentJson, JsonOptions)
                         ?? throw new FormatException("assessment_json 反序列化失败。");

        return new AssessmentVersionDescriptor(
            AssessmentVersionId: reader.GetInt64(0),
            AssessmentId: reader.GetString(1),
            Version: reader.GetString(2),
            DisplayName: reader.GetString(3),
            OwnerType: reader.GetString(4),
            OwnerUserId: reader.IsDBNull(5) ? null : reader.GetString(5),
            Assessment: assessment,
            PromptVersionId: reader.GetInt64(7),
            PromptKey: reader.GetString(8),
            PromptVersion: reader.GetString(9),
            IsPublished: reader.GetInt64(10) == 1,
            CreatedAtUtc: DateTimeOffset.Parse(reader.GetString(11)));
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

    private static string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("路径不能为空。", nameof(path));

        // 相对路径统一基于程序基目录，避免工作目录变化带来的路径漂移。
        return Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
    }

    private sealed class SystemAssessmentSeedDocument
    {
        public required string AssessmentId { get; init; }
        public required string Version { get; init; }
        public required string DisplayName { get; init; }
        public required string PromptKey { get; init; }
        public required string PromptVersion { get; init; }
        public required string PromptFile { get; init; }
        public bool IsPublished { get; init; } = true;
        public required Assessment Assessment { get; init; }
    }
}
