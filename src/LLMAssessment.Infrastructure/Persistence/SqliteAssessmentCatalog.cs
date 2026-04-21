using System.Data;
using System.Text.Json;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.TemplateCatalog;
using LLMAssessment.Core.Utilities;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Infrastructure.Persistence;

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

    private readonly string _connectionString;

    private readonly ILogger<SqliteAssessmentCatalog> _logger;
    private readonly TemplateCatalogOptions _options;
    private readonly string _resolvedDatabasePath;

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
            var seed = JsonSerializer.Deserialize<SystemTemplateSeedDocument>(text, JsonOptions)
                       ?? throw new FormatException($"模板文件解析失败: {file}");

            ValidateSystemTemplateSeed(seed, file);

            var prompt = await LoadPromptSeedSpecAsync(
                    promptDirectory,
                    seed.PromptKey,
                    seed.PromptVersion,
                    seed.PromptFile,
                    "主 Prompt",
                    ct)
                .ConfigureAwait(false);

            PromptSeedSpec? scoringPrompt = null;
            if (HasScoringPrompt(seed))
            {
                scoringPrompt = await LoadPromptSeedSpecAsync(
                        promptDirectory,
                        seed.ScoringPromptKey!,
                        seed.ScoringPromptVersion!,
                        seed.ScoringPromptFile!,
                        "评分 Prompt",
                        ct)
                    .ConfigureAwait(false);
            }

            PromptSeedSpec? resultPrompt = null;
            if (HasResultPrompt(seed))
            {
                resultPrompt = await LoadPromptSeedSpecAsync(
                        promptDirectory,
                        seed.ResultPromptKey!,
                        seed.ResultPromptVersion!,
                        seed.ResultPromptFile!,
                        "结果分析 Prompt",
                        ct)
                    .ConfigureAwait(false);
            }

            await UpsertAssessmentVersionAsync(
                    "system",
                    null,
                    seed.AssessmentId,
                    seed.DisplayName,
                    seed.Version,
                    seed.Assessment,
                    prompt,
                    scoringPrompt,
                    resultPrompt,
                    seed.IsPublished,
                    true,
                    ct)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task<long> CreateUserAssessmentVersionAsync(
        CreateUserTemplateVersionRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var assessment = request.AssessmentDefinition ?? throw new ArgumentException("AssessmentDefinition 不能为空。", nameof(request));
        var prompt = CreatePromptSeedSpec(
            assessment.PromptKey,
            request.PromptVersion,
            request.PromptContent,
            "主 Prompt");

        return UpsertAssessmentVersionAsync(
            "user",
            request.OwnerUserId,
            assessment.Id,
            assessment.Title,
            assessment.Version,
            assessment,
            prompt,
            null,
            null,
            request.IsPublished,
            false,
            ct);
    }

    /// <inheritdoc />
    public async Task<TemplateVersionDetail?> GetAssessmentVersionAsync(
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
    public async Task<TemplateVersionDetail?> GetAssessmentVersionAsync(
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

    /// <inheritdoc />
    public async Task<IReadOnlyList<TemplateVersionSummary>> ListSystemTemplateVersionSummariesAsync(
        CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = ListLatestSystemTemplateVersionsSql;

        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await ReadSummaryListAsync(reader, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TemplateVersionSummary>> ListUserTemplateVersionSummariesAsync(
        string ownerUserId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerUserId);

        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = ListLatestUserTemplateVersionsSql;
        command.Parameters.AddWithValue("$owner_user_id", ownerUserId);

        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await ReadSummaryListAsync(reader, ct).ConfigureAwait(false);
    }

    private async Task<long> UpsertAssessmentVersionAsync(
        string ownerType,
        string? ownerUserId,
        string assessmentId,
        string displayName,
        string assessmentVersion,
        AssessmentDefinition assessment,
        PromptSeedSpec prompt,
        PromptSeedSpec? scoringPrompt,
        PromptSeedSpec? resultPrompt,
        bool isPublished,
        bool isSystemPrompt,
        CancellationToken ct)
    {
        ValidateTemplateIdentity(ownerType, ownerUserId, assessmentId, displayName, assessmentVersion, prompt.Key,
            prompt.Version);
        ArgumentNullException.ThrowIfNull(assessment);

        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        var nowUtc = DateTimeOffset.UtcNow;
        var normalizedPromptContent = ChecksumUtil.NormalizeText(prompt.Content);
        var promptChecksum = ChecksumUtil.ComputeSha256Hex(normalizedPromptContent);

        var normalizedAssessmentJson = ChecksumUtil.NormalizeText(JsonSerializer.Serialize(assessment, JsonOptions));
        var assessmentChecksumInput =
            $"{normalizedAssessmentJson}\n#promptKey={prompt.Key}\n#promptVersion={prompt.Version}";
        var assessmentChecksum = ChecksumUtil.ComputeSha256Hex(assessmentChecksumInput);

        // 三段式事务：prompt -> definition -> version，确保引用完整。
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct)
                .ConfigureAwait(false);

        var promptVersionId = await UpsertPromptVersionAsync(
                connection,
                transaction,
                prompt.Key,
                prompt.Version,
                normalizedPromptContent,
                promptChecksum,
                isSystemPrompt,
                nowUtc,
                ct)
            .ConfigureAwait(false);

        if (scoringPrompt is not null)
        {
            var normalizedScoringPromptContent = ChecksumUtil.NormalizeText(scoringPrompt.Content);
            var scoringPromptChecksum = ChecksumUtil.ComputeSha256Hex(normalizedScoringPromptContent);

            await UpsertPromptVersionAsync(
                    connection,
                    transaction,
                    scoringPrompt.Key,
                    scoringPrompt.Version,
                    normalizedScoringPromptContent,
                    scoringPromptChecksum,
                    isSystemPrompt,
                    nowUtc,
                    ct)
                .ConfigureAwait(false);
        }

        if (resultPrompt is not null)
        {
            var normalizedResultPromptContent = ChecksumUtil.NormalizeText(resultPrompt.Content);
            var resultPromptChecksum = ChecksumUtil.ComputeSha256Hex(normalizedResultPromptContent);

            await UpsertPromptVersionAsync(
                    connection,
                    transaction,
                    resultPrompt.Key,
                    resultPrompt.Version,
                    normalizedResultPromptContent,
                    resultPromptChecksum,
                    isSystemPrompt,
                    nowUtc,
                    ct)
                .ConfigureAwait(false);
        }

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

    /// <summary>
    ///     校验系统模板种子文档的一致性约束。
    /// </summary>
    private static void ValidateSystemTemplateSeed(SystemTemplateSeedDocument seed, string filePath)
    {
        if (seed.Assessment is null)
            throw new FormatException($"模板文件缺少 assessment 节点: {filePath}");

        if (!string.Equals(seed.Assessment.Id, seed.AssessmentId, StringComparison.Ordinal))
            throw new FormatException(
                $"模板文件 AssessmentId 与 assessment.id 不一致: {filePath} | {seed.AssessmentId} != {seed.Assessment.Id}");

        if (!string.Equals(seed.Assessment.Version, seed.Version, StringComparison.Ordinal))
            throw new FormatException(
                $"模板文件 Version 与 assessment.ver 不一致: {filePath} | {seed.Version} != {seed.Assessment.Version}");

        if (!string.Equals(seed.Assessment.PromptKey, seed.PromptKey, StringComparison.Ordinal))
            throw new FormatException(
                $"模板文件 PromptKey 与 assessment.prompt_key 不一致: {filePath} | {seed.PromptKey} != {seed.Assessment.PromptKey}");

        var hasScoringPrompt = ValidateOptionalTriple(
            seed.ScoringPromptKey,
            seed.ScoringPromptVersion,
            seed.ScoringPromptFile,
            "评分 Prompt 字段（scoringPromptKey/scoringPromptVersion/scoringPromptFile）",
            filePath);

        if (hasScoringPrompt)
        {
            var expectedScoringPromptKey = $"{seed.PromptKey}.text_scoring";
            if (!string.Equals(seed.ScoringPromptKey, expectedScoringPromptKey, StringComparison.Ordinal))
                throw new FormatException(
                    $"模板文件评分 PromptKey 必须为主 PromptKey 的 .text_scoring 后缀: {filePath} | {seed.ScoringPromptKey} != {expectedScoringPromptKey}");

            if (!string.Equals(seed.ScoringPromptVersion, seed.PromptVersion, StringComparison.Ordinal))
                throw new FormatException(
                    $"模板文件评分 PromptVersion 必须与主 PromptVersion 一致: {filePath} | {seed.ScoringPromptVersion} != {seed.PromptVersion}");
        }

        var hasResultPrompt = ValidateOptionalTriple(
            seed.ResultPromptKey,
            seed.ResultPromptVersion,
            seed.ResultPromptFile,
            "结果 Prompt 字段（resultPromptKey/resultPromptVersion/resultPromptFile）",
            filePath);

        if (!hasResultPrompt)
            return;

        var expectedResultPromptKey = $"{seed.PromptKey}.result_analysis";
        if (!string.Equals(seed.ResultPromptKey, expectedResultPromptKey, StringComparison.Ordinal))
            throw new FormatException(
                $"模板文件结果 PromptKey 必须为主 PromptKey 的 .result_analysis 后缀: {filePath} | {seed.ResultPromptKey} != {expectedResultPromptKey}");

        if (!string.Equals(seed.ResultPromptVersion, seed.PromptVersion, StringComparison.Ordinal))
            throw new FormatException(
                $"模板文件结果 PromptVersion 必须与主 PromptVersion 一致: {filePath} | {seed.ResultPromptVersion} != {seed.PromptVersion}");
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

    private static bool ValidateOptionalTriple(
        string? first,
        string? second,
        string? third,
        string fieldSetName,
        string location)
    {
        var hasFirst = !string.IsNullOrWhiteSpace(first);
        var hasSecond = !string.IsNullOrWhiteSpace(second);
        var hasThird = !string.IsNullOrWhiteSpace(third);
        var hasAny = hasFirst || hasSecond || hasThird;

        if (hasAny && !(hasFirst && hasSecond && hasThird))
            throw new FormatException($"{fieldSetName} 必须同时存在: {location}");

        return hasAny;
    }

    private static bool HasScoringPrompt(SystemTemplateSeedDocument seed)
    {
        return !string.IsNullOrWhiteSpace(seed.ScoringPromptKey);
    }

    private static bool HasResultPrompt(SystemTemplateSeedDocument seed)
    {
        return !string.IsNullOrWhiteSpace(seed.ResultPromptKey);
    }

    private static PromptSeedSpec CreatePromptSeedSpec(
        string? promptKey,
        string? promptVersion,
        string? promptContent,
        string promptName)
    {
        if (string.IsNullOrWhiteSpace(promptKey))
            throw new ArgumentException($"{promptName} Key 不能为空。", nameof(promptKey));

        if (string.IsNullOrWhiteSpace(promptVersion))
            throw new ArgumentException($"{promptName} Version 不能为空。", nameof(promptVersion));

        if (string.IsNullOrWhiteSpace(promptContent))
            throw new ArgumentException($"{promptName} 内容不能为空。", nameof(promptContent));

        return new PromptSeedSpec(promptKey.Trim(), promptVersion.Trim(), promptContent);
    }

    private static async Task<PromptSeedSpec> LoadPromptSeedSpecAsync(
        string promptDirectory,
        string promptKey,
        string promptVersion,
        string promptFile,
        string promptName,
        CancellationToken ct)
    {
        var promptFilePath = Path.Combine(promptDirectory, promptFile);
        if (!File.Exists(promptFilePath))
            throw new FileNotFoundException($"系统模板指定的{promptName}文件不存在: {promptFilePath}", promptFilePath);

        var promptContent = await File.ReadAllTextAsync(promptFilePath, ct).ConfigureAwait(false);
        return CreatePromptSeedSpec(promptKey, promptVersion, promptContent, promptName);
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

    private static async Task<TemplateVersionDetail?> ReadDescriptorAsync(
        SqliteDataReader reader,
        CancellationToken ct)
    {
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            return null;

        var assessmentJson = reader.GetString(6);
        var assessment = JsonSerializer.Deserialize<AssessmentDefinition>(assessmentJson, JsonOptions)
                         ?? throw new FormatException("assessment_json 反序列化失败。");

        return new TemplateVersionDetail(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            assessment,
            reader.GetInt64(7),
            reader.GetString(8),
            reader.GetString(9),
            reader.GetInt64(10) == 1,
            DateTimeOffset.Parse(reader.GetString(11)));
    }

    private static async Task<IReadOnlyList<TemplateVersionSummary>> ReadSummaryListAsync(
        SqliteDataReader reader,
        CancellationToken ct)
    {
        var list = new List<TemplateVersionSummary>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var assessmentJson = reader.GetString(6);
            var assessment = JsonSerializer.Deserialize<AssessmentDefinition>(assessmentJson, JsonOptions)
                             ?? throw new FormatException("assessment_json 反序列化失败。");

            list.Add(new TemplateVersionSummary(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                assessment.Description,
                reader.GetString(7),
                reader.GetString(8),
                reader.GetInt64(9) == 1,
                DateTimeOffset.Parse(reader.GetString(10))));
        }

        return list;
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

    /// <summary>
    ///     系统模板种子文档（*.assessment.json）的反序列化模型。
    ///     外层字段用于目录元数据，内层 <c>assessment</c> 字段是模板正文定义。
    /// </summary>
    private sealed class SystemTemplateSeedDocument
    {
        public required string AssessmentId { get; init; }
        public required string Version { get; init; }
        public required string DisplayName { get; init; }
        public required string PromptKey { get; init; }
        public required string PromptVersion { get; init; }
        public required string PromptFile { get; init; }
        public string? ScoringPromptKey { get; init; }
        public string? ScoringPromptVersion { get; init; }
        public string? ScoringPromptFile { get; init; }
        public string? ResultPromptKey { get; init; }
        public string? ResultPromptVersion { get; init; }
        public string? ResultPromptFile { get; init; }
        public bool IsPublished { get; init; } = true;
        /// <summary>
        ///     对应 JSON 字段 <c>assessment</c>：模板正文定义。
        /// </summary>
        public required AssessmentDefinition Assessment { get; init; }
    }

    private sealed record PromptSeedSpec(
        string Key,
        string Version,
        string Content);
}
