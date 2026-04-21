using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Infrastructure.Llm;
using LLMAssessment.Infrastructure.Mock;
using LLMAssessment.Infrastructure.Persistence;
using LLMAssessment.Infrastructure.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LLMAssessment.Infrastructure.DependencyInjection;

/// <summary>
///     Infrastructure 层服务注册入口。
/// </summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    ///     注册 Infrastructure 层服务，并注入基础运行时配置。
    /// </summary>
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        TemplateCatalogOptions? templateCatalogOptions = null,
        SystemLlmOptions? systemLlmOptions = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IOptions<TemplateCatalogOptions>>(_ =>
            Options.Create(templateCatalogOptions ?? new TemplateCatalogOptions()));

        services.AddSingleton<IOptions<SystemLlmOptions>>(_ =>
            Options.Create(systemLlmOptions ?? new SystemLlmOptions()));

        services.AddSingleton<IAssessmentCatalog, SqliteAssessmentCatalog>();
        services.AddSingleton<ISessionStore, SqliteSessionStore>();
        services.AddSingleton<IAssessmentResultStore, SqliteAssessmentResultStore>();

        services.AddSingleton<IPromptTemplateProvider, SqlitePromptTemplateProvider>();
        services.AddSingleton<ILlmKernelFactory, LlmKernelFactory>();
        services.AddSingleton<KernelCoordinator>();
        services.AddSingleton<LlmTextAnswerScorer>();
        services.AddSingleton<MvpTextAnswerScorer>();
        services.AddSingleton<ITextAnswerScorer, RuntimeTextAnswerScorer>();

        services.AddTransient<LlmQuestionSource>();
        services.AddSingleton<MvpQuestionSource>();
        services.AddTransient<IQuestionSource, RuntimeQuestionSource>();

        return services;
    }
}
