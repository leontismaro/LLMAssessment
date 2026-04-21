using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LLMAssessment.Core.DependencyInjection;

/// <summary>
///     Core 层服务注册入口。
/// </summary>
public static class CoreServiceCollectionExtensions
{
    /// <summary>
    ///     注册 Core 层无基础设施依赖的服务。
    /// </summary>
    public static IServiceCollection AddCoreServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<PromptTemplateParser>();
        services.AddSingleton<ISystemPromptBuilder, SystemPromptBuilder>();
        services.AddSingleton<IQuestionChatHistoryBuilder, QuestionChatHistoryBuilder>();
        services.AddSingleton<ITextScoringChatHistoryBuilder, TextScoringChatHistoryBuilder>();
        services.AddSingleton<IResultAnalysisChatHistoryBuilder, ResultAnalysisChatHistoryBuilder>();
        services.AddSingleton<SessionFactory>();

        return services;
    }
}
