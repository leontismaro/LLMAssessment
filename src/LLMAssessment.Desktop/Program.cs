using Avalonia;
using LLMAssessment.App.DependencyInjection;
using ReactiveUI.Avalonia;
using Application = LLMAssessment.App.Application;

namespace LLMAssessment.Desktop;

internal sealed class Program
{
    // 初始化入口：AppMain 之前不要调用依赖 UI 上下文的 API。
    [STAThread]
    public static void Main(string[] args)
    {
        AppHost.Initialize();

        BuildAvaloniaApp()
            .StartWithClassicDesktopLifetime(args);
    }

    // Avalonia 启动配置，设计器也会调用此方法。
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<Application>()
            .UsePlatformDetect()
            .WithInterFont()
            .UseReactiveUI()
            .LogToTrace();
    }
}
