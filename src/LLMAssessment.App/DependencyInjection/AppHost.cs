using LLMAssessment.Core.DependencyInjection;
using LLMAssessment.Core.Models.Configuration;
using LLMAssessment.Infrastructure.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LLMAssessment.App.DependencyInjection;

/// <summary>
///     Avalonia 应用根容器（Composition Root）。
/// </summary>
public static class AppHost
{
    private static readonly object SyncRoot = new();
    private static IServiceProvider? _services;

    /// <summary>
    ///     已构建的全局服务提供器。
    /// </summary>
    public static IServiceProvider Services =>
        _services ?? throw new InvalidOperationException("应用容器尚未初始化，请先调用 Initialize。");

    /// <summary>
    ///     初始化应用容器（幂等）。
    /// </summary>
    public static void Initialize(Action<AppHostOptions>? configure = null)
    {
        if (_services is not null)
            return;

        lock (SyncRoot)
        {
            if (_services is not null)
                return;

            var options = new AppHostOptions();
            configure?.Invoke(options);

            var services = new ServiceCollection();

            services.AddSingleton<ILoggerFactory>(_ =>
            {
                var enableDebugLogging = string.Equals(
                    Environment.GetEnvironmentVariable("APP_DEBUG_LOG"),
                    "true",
                    StringComparison.OrdinalIgnoreCase);

                var prettyHttpLog = string.Equals(
                    Environment.GetEnvironmentVariable("LLM_HTTP_LOG_FORMAT"),
                    "pretty",
                    StringComparison.OrdinalIgnoreCase);

                return LoggerFactory.Create(builder =>
                {
                    builder.SetMinimumLevel(enableDebugLogging ? LogLevel.Debug : LogLevel.Information);
                    builder.AddSimpleConsole(console =>
                    {
                        console.TimestampFormat = "HH:mm:ss ";
                        console.SingleLine = !(enableDebugLogging && prettyHttpLog);
                    });
                });
            });
            services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));

            services.AddCoreServices();
            services.AddInfrastructureServices(options.TemplateCatalog, options.SystemLlm);
            services.AddAppServices();

            _services = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });
        }
    }
}

/// <summary>
///     AppHost 初始化配置。
/// </summary>
public sealed class AppHostOptions
{
    /// <summary>
    ///     模板目录/数据库配置。
    /// </summary>
    public TemplateCatalogOptions TemplateCatalog { get; } = new();

    /// <summary>
    ///     系统 LLM 默认配置。
    /// </summary>
    public SystemLlmOptions SystemLlm { get; } = new();
}
