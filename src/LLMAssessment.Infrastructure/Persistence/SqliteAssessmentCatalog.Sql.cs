namespace LLMAssessment.Infrastructure.Persistence;

public sealed partial class SqliteAssessmentCatalog
{
    // Schema 初始化 SQL
    private const string EnableWalSql = "PRAGMA journal_mode = WAL;";

    private const string CreatePromptVersionsTableSql = """
                                                        CREATE TABLE IF NOT EXISTS prompt_versions (
                                                            prompt_version_id INTEGER PRIMARY KEY AUTOINCREMENT,
                                                            prompt_key TEXT NOT NULL,
                                                            version TEXT NOT NULL,
                                                            content TEXT NOT NULL,
                                                            checksum TEXT NOT NULL,
                                                            checksum_algo TEXT NOT NULL DEFAULT 'sha256',
                                                            is_system INTEGER NOT NULL DEFAULT 0,
                                                            created_at_utc TEXT NOT NULL,
                                                            UNIQUE (prompt_key, version)
                                                        );
                                                        """;

    private const string CreateAssessmentDefinitionsTableSql = """
                                                               CREATE TABLE IF NOT EXISTS assessment_definitions (
                                                                   assessment_id TEXT PRIMARY KEY,
                                                                   owner_type TEXT NOT NULL,
                                                                   owner_user_id TEXT NULL,
                                                                   display_name TEXT NOT NULL,
                                                                   created_at_utc TEXT NOT NULL
                                                               );
                                                               """;

    private const string CreateAssessmentVersionsTableSql = """
                                                            CREATE TABLE IF NOT EXISTS assessment_versions (
                                                                assessment_version_id INTEGER PRIMARY KEY AUTOINCREMENT,
                                                                assessment_id TEXT NOT NULL,
                                                                version TEXT NOT NULL,
                                                                assessment_json TEXT NOT NULL,
                                                                prompt_version_id INTEGER NOT NULL,
                                                                checksum TEXT NOT NULL,
                                                                checksum_algo TEXT NOT NULL DEFAULT 'sha256',
                                                                is_published INTEGER NOT NULL DEFAULT 1,
                                                                created_at_utc TEXT NOT NULL,
                                                                UNIQUE (assessment_id, version),
                                                                FOREIGN KEY (assessment_id) REFERENCES assessment_definitions(assessment_id) ON DELETE CASCADE,
                                                                FOREIGN KEY (prompt_version_id) REFERENCES prompt_versions(prompt_version_id) ON DELETE RESTRICT
                                                            );
                                                            """;

    private const string CreateSessionSnapshotsTableSql = """
                                                          CREATE TABLE IF NOT EXISTS session_snapshots (
                                                              session_id TEXT PRIMARY KEY,
                                                              schema_version INTEGER NOT NULL,
                                                              status INTEGER NOT NULL,
                                                              assessment_version_id INTEGER NULL,
                                                              plan_json TEXT NOT NULL,
                                                              options_json TEXT NULL,
                                                              metadata_json TEXT NOT NULL,
                                                              current_question_json TEXT NULL,
                                                              current_presented_at_utc TEXT NULL,
                                                              issued_question_sequence INTEGER NOT NULL DEFAULT 0,
                                                              updated_at_utc TEXT NOT NULL
                                                          );
                                                          """;

    private const string CreateSessionAnswersTableSql = """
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

    private const string CreateIndexesSql = """
                                            CREATE INDEX IF NOT EXISTS idx_prompt_versions_key ON prompt_versions(prompt_key);
                                            CREATE INDEX IF NOT EXISTS idx_assessment_versions_assessment_id ON assessment_versions(assessment_id);
                                            CREATE INDEX IF NOT EXISTS idx_session_answers_session_id ON session_answers(session_id);
                                            """;

    // 查询/写入 SQL
    private const string GetAssessmentVersionByIdSql = """
                                                       SELECT
                                                           av.assessment_version_id,
                                                           av.assessment_id,
                                                           av.version,
                                                           ad.display_name,
                                                           ad.owner_type,
                                                           ad.owner_user_id,
                                                           av.assessment_json,
                                                           av.prompt_version_id,
                                                           pv.prompt_key,
                                                           pv.version AS prompt_version,
                                                           av.is_published,
                                                           av.created_at_utc
                                                       FROM assessment_versions av
                                                       INNER JOIN assessment_definitions ad ON ad.assessment_id = av.assessment_id
                                                       INNER JOIN prompt_versions pv ON pv.prompt_version_id = av.prompt_version_id
                                                       WHERE av.assessment_version_id = $assessment_version_id;
                                                       """;

    private const string GetAssessmentVersionByBusinessVersionSql = """
                                                                    SELECT
                                                                        av.assessment_version_id,
                                                                        av.assessment_id,
                                                                        av.version,
                                                                        ad.display_name,
                                                                        ad.owner_type,
                                                                        ad.owner_user_id,
                                                                        av.assessment_json,
                                                                        av.prompt_version_id,
                                                                        pv.prompt_key,
                                                                        pv.version AS prompt_version,
                                                                        av.is_published,
                                                                        av.created_at_utc
                                                                    FROM assessment_versions av
                                                                    INNER JOIN assessment_definitions ad ON ad.assessment_id = av.assessment_id
                                                                    INNER JOIN prompt_versions pv ON pv.prompt_version_id = av.prompt_version_id
                                                                    WHERE av.assessment_id = $assessment_id AND av.version = $version;
                                                                    """;

    private const string ListLatestSystemTemplateVersionsSql = """
                                                               SELECT
                                                                   av.assessment_version_id,
                                                                   av.assessment_id,
                                                                   av.version,
                                                                   ad.display_name,
                                                                   ad.owner_type,
                                                                   ad.owner_user_id,
                                                                   av.assessment_json,
                                                                   pv.prompt_key,
                                                                   pv.version AS prompt_version,
                                                                   av.is_published,
                                                                   av.created_at_utc
                                                               FROM assessment_versions av
                                                               INNER JOIN assessment_definitions ad ON ad.assessment_id = av.assessment_id
                                                               INNER JOIN prompt_versions pv ON pv.prompt_version_id = av.prompt_version_id
                                                               WHERE ad.owner_type = 'system'
                                                                 AND av.assessment_version_id = (
                                                                     SELECT av2.assessment_version_id
                                                                     FROM assessment_versions av2
                                                                     WHERE av2.assessment_id = av.assessment_id
                                                                     ORDER BY av2.created_at_utc DESC, av2.assessment_version_id DESC
                                                                     LIMIT 1
                                                                 )
                                                               ORDER BY av.created_at_utc DESC, av.assessment_version_id DESC;
                                                               """;

    private const string ListLatestUserTemplateVersionsSql = """
                                                             SELECT
                                                                 av.assessment_version_id,
                                                                 av.assessment_id,
                                                                 av.version,
                                                                 ad.display_name,
                                                                 ad.owner_type,
                                                                 ad.owner_user_id,
                                                                 av.assessment_json,
                                                                 pv.prompt_key,
                                                                 pv.version AS prompt_version,
                                                                 av.is_published,
                                                                 av.created_at_utc
                                                             FROM assessment_versions av
                                                             INNER JOIN assessment_definitions ad ON ad.assessment_id = av.assessment_id
                                                             INNER JOIN prompt_versions pv ON pv.prompt_version_id = av.prompt_version_id
                                                             WHERE ad.owner_type = 'user'
                                                               AND ad.owner_user_id = $owner_user_id
                                                               AND av.assessment_version_id = (
                                                                   SELECT av2.assessment_version_id
                                                                   FROM assessment_versions av2
                                                                   WHERE av2.assessment_id = av.assessment_id
                                                                   ORDER BY av2.created_at_utc DESC, av2.assessment_version_id DESC
                                                                   LIMIT 1
                                                               )
                                                             ORDER BY av.created_at_utc DESC, av.assessment_version_id DESC;
                                                             """;

    private const string SelectPromptVersionSql = """
                                                  SELECT prompt_version_id, checksum
                                                  FROM prompt_versions
                                                  WHERE prompt_key = $prompt_key AND version = $version;
                                                  """;

    private const string InsertPromptVersionSql = """
                                                  INSERT INTO prompt_versions (
                                                      prompt_key,
                                                      version,
                                                      content,
                                                      checksum,
                                                      checksum_algo,
                                                      is_system,
                                                      created_at_utc
                                                  )
                                                  VALUES (
                                                      $prompt_key,
                                                      $version,
                                                      $content,
                                                      $checksum,
                                                      'sha256',
                                                      $is_system,
                                                      $created_at_utc
                                                  );
                                                  SELECT last_insert_rowid();
                                                  """;

    private const string SelectAssessmentDefinitionOwnerSql = """
                                                              SELECT owner_type, owner_user_id
                                                              FROM assessment_definitions
                                                              WHERE assessment_id = $assessment_id;
                                                              """;

    private const string UpdateAssessmentDefinitionDisplayNameSql = """
                                                                    UPDATE assessment_definitions
                                                                    SET display_name = $display_name
                                                                    WHERE assessment_id = $assessment_id;
                                                                    """;

    private const string InsertAssessmentDefinitionSql = """
                                                         INSERT INTO assessment_definitions (
                                                             assessment_id,
                                                             owner_type,
                                                             owner_user_id,
                                                             display_name,
                                                             created_at_utc
                                                         )
                                                         VALUES (
                                                             $assessment_id,
                                                             $owner_type,
                                                             $owner_user_id,
                                                             $display_name,
                                                             $created_at_utc
                                                         );
                                                         """;

    private const string SelectAssessmentVersionSql = """
                                                      SELECT assessment_version_id, checksum
                                                      FROM assessment_versions
                                                      WHERE assessment_id = $assessment_id AND version = $version;
                                                      """;

    private const string InsertAssessmentVersionSql = """
                                                      INSERT INTO assessment_versions (
                                                          assessment_id,
                                                          version,
                                                          assessment_json,
                                                          prompt_version_id,
                                                          checksum,
                                                          checksum_algo,
                                                          is_published,
                                                          created_at_utc
                                                      )
                                                      VALUES (
                                                          $assessment_id,
                                                          $version,
                                                          $assessment_json,
                                                          $prompt_version_id,
                                                          $checksum,
                                                          'sha256',
                                                          $is_published,
                                                          $created_at_utc
                                                      );
                                                      SELECT last_insert_rowid();
                                                      """;
}
