using LLMAssessment.App.ViewModels;
using LLMAssessment.App.Views;
using LLMAssessment.App.Views.Pages;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.App.ServiceContracts;
using LLMAssessment.App.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LLMAssessment.App.DependencyInjection;

/// <summary>
///     App 层 UI 服务注册入口。
/// </summary>
public static class AppServiceCollectionExtensions
{
    /// <summary>
    ///     注册 UI 相关对象（View / ViewModel）。
    /// </summary>
    public static IServiceCollection AddAppServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<Func<IQuestionSource>>(sp => () => sp.GetRequiredService<IQuestionSource>());
        services.AddSingleton<IAppSettingsService, AppSettingsService>();
        services.AddSingleton<IHomeDataService, SqliteHomeDataService>();
        services.AddSingleton<IAssessmentSessionCoordinator, AssessmentSessionCoordinator>();
        services.AddSingleton<MvpAssessmentResultGenerator>();
        services.AddSingleton<LlmAssessmentResultGenerator>();
        services.AddSingleton<RuntimeAssessmentResultGenerator>();
        services.AddSingleton<IAssessmentResultService, AssessmentResultService>();
        services.AddSingleton<ITemplateAuthoringService, TemplateAuthoringService>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<MainView>();
        services.AddTransient<HomePage>();
        services.AddTransient<AssessmentPage>();
        services.AddTransient<CreateTemplatePage>();
        services.AddTransient<MainWindow>();

        return services;
    }
}
