using System.Collections.Immutable;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Services;
using LLMAssessment.Infrastructure.Llm;
using LLMAssessment.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Cli.Utilities;

/// <summary>
///     本地冒烟测试：拉取题目并模拟作答。
/// </summary>
internal static class SmokeTestRunner
{
    private const int TargetQuestionCount = 30;
    private static readonly TimeSpan AnswerInterval = TimeSpan.FromSeconds(3);

    public static async Task<int> RunAsync()
    {
        var apiKey = ResolveApiKey();
        var provider = GetEnv("LLM_PROVIDER") ?? "openai";
        var modelId = GetEnv("LLM_MODEL_ID") ?? "gpt-4o";
        var endpoint = GetEnv("LLM_ENDPOINT");
        var usePlugin = GetEnvBool("SMOKE_USE_PLUGIN", true);

        var enableDebugLogging = GetEnvBool("SMOKE_DEBUG_LOG", false);
        var prettyHttpLog = string.Equals(GetEnv("LLM_HTTP_LOG_FORMAT"), "pretty", StringComparison.OrdinalIgnoreCase);
        using var loggerFactory = LoggerFactory.Create(builder =>
        {
            if (enableDebugLogging)
            {
                builder.SetMinimumLevel(LogLevel.Debug);
                builder.AddSimpleConsole(options =>
                {
                    options.TimestampFormat = "HH:mm:ss ";
                    options.SingleLine = !prettyHttpLog;
                });
            }
            else
            {
                builder.SetMinimumLevel(LogLevel.Information);
            }
        });

        var llmOptions = new SystemLlmOptions
        {
            DefaultProvider = provider,
            DefaultModelId = modelId,
            GlobalApiKey = apiKey,
            GlobalEndpoint = string.IsNullOrWhiteSpace(endpoint) ? null : endpoint
        };

        var catalogOptions = Options.Create(new TemplateCatalogOptions
        {
            DatabasePath = ResolveCatalogDatabasePath(),
            PromptDirectory = ResolvePromptDirectory(),
            SystemTemplateDirectory = ResolveSystemTemplateDirectory()
        });

        var assessmentCatalog = new SqliteAssessmentCatalog(
            catalogOptions,
            loggerFactory.CreateLogger<SqliteAssessmentCatalog>());
        await assessmentCatalog.EnsureSchemaAsync().ConfigureAwait(false);
        await assessmentCatalog.SeedSystemTemplatesAsync().ConfigureAwait(false);
        var sessionStore = new SqliteSessionStore(catalogOptions, loggerFactory.CreateLogger<SqliteSessionStore>());
        await sessionStore.EnsureSchemaAsync().ConfigureAwait(false);

        var mbtiVersion = await assessmentCatalog
            .GetAssessmentVersionAsync("MBTI_V1", "1.0.0")
            .ConfigureAwait(false);
        if (mbtiVersion is null)
            throw new InvalidOperationException("未找到系统模板 MBTI_V1@1.0.0。");

        var templateParser = new PromptTemplateParser();
        var templateStore = new SqlitePromptTemplateProvider(templateParser, catalogOptions);
        var promptBuilder = new SystemPromptBuilder();
        var kernelFactory =
            new LlmKernelFactory(Options.Create(llmOptions), loggerFactory.CreateLogger<LlmKernelFactory>());
        var kernelCoordinator = new KernelCoordinator(loggerFactory.CreateLogger<KernelCoordinator>());
        var questionSource = new LlmQuestionSource(
            templateStore,
            promptBuilder,
            kernelFactory,
            kernelCoordinator);

        var sessionFactory = new SessionFactory(loggerFactory, sessionStore);
        var plan = BuildPlan(
            mbtiVersion.AssessmentDefinition,
            mbtiVersion.AssessmentVersionId,
            mbtiVersion.PromptVersion);

        var sessionOptions = new SessionOptions
        {
            QueueCapacity = 20,
            BatchSize = 10,
            ProducerMaxRetries = 3,
            UsePlugin = usePlugin
        };
        sessionOptions.ValidateOrThrow();

        var session = sessionFactory.Create(plan, questionSource, sessionOptions);

        Console.WriteLine($"[Smoke] 开始会话 SessionId={plan.SessionId} 使用工具模式={usePlugin} DebugLog={enableDebugLogging}");
        session.Start();

        try
        {
            for (var i = 1; i <= TargetQuestionCount; i++)
            {
                var question = await session.GetQuestionAsync().ConfigureAwait(false);
                var answer = CreateAnswer(question);
                await session.SubmitAnswerAsync(answer).ConfigureAwait(false);

                var (queueStock, queueCapacity, pendingEnqueueStock) = session.GetPipelineInventory();
                Console.WriteLine(
                    $"[Smoke] {i}/{TargetQuestionCount} 已作答: {question.Id} ({question.Type}) " +
                    $"队列库存={queueStock}/{queueCapacity} 待入队={pendingEnqueueStock}");

                if (i < TargetQuestionCount)
                    await Task.Delay(AnswerInterval).ConfigureAwait(false);
            }
        }
        finally
        {
            await session.CompleteAsync().ConfigureAwait(false);
            await session.DisposeAsync().ConfigureAwait(false);
        }

        Console.WriteLine("[Smoke] 完成。");
        return 0;
    }

    private static SessionPlan BuildPlan(
        AssessmentDefinition assessment,
        long assessmentVersionId,
        string promptVersion)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        ArgumentException.ThrowIfNullOrWhiteSpace(promptVersion);

        var config = new AssessmentConfig(
            TestType.MBTI,
            TargetQuestionCount,
            "zh-CN",
            QuestionStyles.Direct);

        return new SessionPlan(
            $"smoke-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}",
            assessment,
            config,
            UserProfile.Anonymous,
            DateTime.UtcNow,
            assessmentVersionId,
            promptVersion);
    }

    private static string ResolveCatalogDatabasePath()
    {
        return GetEnv("TEMPLATE_CATALOG_DB") ?? new TemplateCatalogOptions().DatabasePath;
    }

    private static string ResolvePromptDirectory()
    {
        var cwd = Directory.GetCurrentDirectory();
        var direct = Path.Combine(cwd, "Prompts");
        if (Directory.Exists(direct))
            return direct;

        var nested = Path.Combine(cwd, "LLMAssessment.Core", "Prompts");
        if (Directory.Exists(nested))
            return nested;

        var srcNested = Path.Combine(cwd, "src", "LLMAssessment.Core", "Prompts");
        if (Directory.Exists(srcNested))
            return srcNested;

        var baseDirect = Path.Combine(AppContext.BaseDirectory, "Prompts");
        if (Directory.Exists(baseDirect))
            return baseDirect;

        var baseNested = Path.Combine(AppContext.BaseDirectory, "LLMAssessment.Core", "Prompts");
        if (Directory.Exists(baseNested))
            return baseNested;

        return "Prompts";
    }

    private static string ResolveSystemTemplateDirectory()
    {
        var cwd = Directory.GetCurrentDirectory();
        var direct = Path.Combine(cwd, "Templates", "System");
        if (Directory.Exists(direct))
            return direct;

        var nested = Path.Combine(cwd, "LLMAssessment.Core", "Templates", "System");
        if (Directory.Exists(nested))
            return nested;

        var srcNested = Path.Combine(cwd, "src", "LLMAssessment.Core", "Templates", "System");
        if (Directory.Exists(srcNested))
            return srcNested;

        var baseDirect = Path.Combine(AppContext.BaseDirectory, "Templates", "System");
        if (Directory.Exists(baseDirect))
            return baseDirect;

        var baseNested = Path.Combine(AppContext.BaseDirectory, "LLMAssessment.Core", "Templates", "System");
        if (Directory.Exists(baseNested))
            return baseNested;

        return "Templates/System";
    }

    private static UserAnswer CreateAnswer(Question question)
    {
        return question.Type switch
        {
            QuestionType.SingleChoice => CreateSingleChoiceAnswer(question),
            QuestionType.LikertScale => CreateLikertScaleAnswer(question),
            QuestionType.MultipleChoice => CreateMultipleChoiceAnswer(question),
            QuestionType.OpenEnded => CreateOpenEndedAnswer(question),
            QuestionType.FillInTheBlank => CreateFillInTheBlankAnswer(question),
            _ => throw new InvalidOperationException($"未支持的题型: {question.Type}")
        };
    }

    private static UserAnswer CreateSingleChoiceAnswer(Question question)
    {
        if (question.Options.IsDefaultOrEmpty)
            throw new InvalidOperationException($"题目 '{question.Id}' 没有可用选项。");

        var optionId = question.Options[0].Id;
        return UserAnswer.SingleChoice(question.Id, optionId);
    }

    private static UserAnswer CreateLikertScaleAnswer(Question question)
    {
        if (question.Options.IsDefaultOrEmpty)
            throw new InvalidOperationException($"题目 '{question.Id}' 没有可用选项。");

        var optionId = question.Options[0].Id;
        return new UserAnswer(
            question.Id,
            QuestionType.LikertScale,
            ImmutableArray.Create(optionId));
    }

    private static UserAnswer CreateMultipleChoiceAnswer(Question question)
    {
        if (question.Options.IsDefaultOrEmpty)
            throw new InvalidOperationException($"题目 '{question.Id}' 没有可用选项。");

        var min = question.MinSelections ?? 1;
        var max = question.MaxSelections ?? question.Options.Length;
        var limit = Math.Min(max, question.Options.Length);
        var count = Math.Clamp(Math.Max(min, 1), 1, limit);

        var optionIds = question.Options
            .Take(count)
            .Select(option => option.Id)
            .ToArray();

        return UserAnswer.MultipleChoice(question.Id, optionIds);
    }

    private static UserAnswer CreateOpenEndedAnswer(Question question)
    {
        var text = BuildText(question.MaxLength, 1);
        return UserAnswer.Create(question.Id, question.Type, [text]);
    }

    private static UserAnswer CreateFillInTheBlankAnswer(Question question)
    {
        var slots = question.ExpectedSlotCount ?? 1;
        if (slots <= 0)
            slots = 1;

        var values = Enumerable.Range(1, slots)
            .Select(index => BuildText(question.MaxLength, index))
            .ToImmutableArray();

        return new UserAnswer(question.Id, question.Type, values);
    }

    private static string BuildText(int? maxLength, int index)
    {
        var text = $"smoke-{index}";
        if (maxLength.HasValue && maxLength.Value > 0 && text.Length > maxLength.Value)
            return text[..maxLength.Value];

        return text;
    }

    private static string ResolveApiKey()
    {
        var apiKey = GetEnv("LLM_API_KEY") ?? GetEnv("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("缺少 LLM API Key。请设置 LLM_API_KEY 或 OPENAI_API_KEY。");

        return apiKey;
    }

    private static string? GetEnv(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static bool GetEnvBool(string name, bool defaultValue)
    {
        var raw = GetEnv(name);
        return raw is null ? defaultValue : bool.TryParse(raw, out var parsed) && parsed;
    }
}
