using LLMAssessment.Cli.Utilities;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

if (args.Contains("--init-templates", StringComparer.OrdinalIgnoreCase))
{
    await InitializeTemplateCatalogAsync().ConfigureAwait(false);
    return 0;
}

if (args.Contains("--smoke", StringComparer.OrdinalIgnoreCase))
    return await SmokeTestRunner.RunAsync();

Console.WriteLine("Hello, World!");
return 0;

static async Task InitializeTemplateCatalogAsync()
{
    using var loggerFactory = LoggerFactory.Create(builder =>
    {
        builder.SetMinimumLevel(LogLevel.Information);
        builder.AddSimpleConsole();
    });

    var options = Options.Create(new TemplateCatalogOptions
    {
        PromptDirectory = ResolvePromptDirectory(),
        SystemTemplateDirectory = ResolveSystemTemplateDirectory()
    });
    var catalog = new SqliteAssessmentCatalog(options, loggerFactory.CreateLogger<SqliteAssessmentCatalog>());
    var sessionStore = new SqliteSessionStore(options, loggerFactory.CreateLogger<SqliteSessionStore>());

    await catalog.EnsureSchemaAsync().ConfigureAwait(false);
    await catalog.SeedSystemTemplatesAsync().ConfigureAwait(false);
    await sessionStore.EnsureSchemaAsync().ConfigureAwait(false);

    Console.WriteLine("模板目录初始化完成。");
}

static string ResolvePromptDirectory()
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

static string ResolveSystemTemplateDirectory()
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