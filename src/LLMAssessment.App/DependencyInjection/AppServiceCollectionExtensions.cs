using LLMAssessment.App.ViewModels;
using LLMAssessment.App.Views;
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

        services.AddTransient<MainViewModel>();
        services.AddTransient<MainView>();
        services.AddTransient<MainWindow>();

        return services;
    }
}
