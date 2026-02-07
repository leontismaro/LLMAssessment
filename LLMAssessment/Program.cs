// See https://aka.ms/new-console-template for more information

using LLMAssessment.Models.Configuration;
using LLMAssessment.Services.Persistence;
using LLMAssessment.Utilities;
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

    var options = Options.Create(new TemplateCatalogOptions());
    var catalog = new SqliteAssessmentCatalog(options, loggerFactory.CreateLogger<SqliteAssessmentCatalog>());
    var sessionStore = new SqliteSessionStore(options, loggerFactory.CreateLogger<SqliteSessionStore>());

    await catalog.EnsureSchemaAsync().ConfigureAwait(false);
    await catalog.SeedSystemTemplatesAsync().ConfigureAwait(false);
    await sessionStore.EnsureSchemaAsync().ConfigureAwait(false);

    Console.WriteLine("模板目录初始化完成。");
}
