using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LLMAssessment.App.DependencyInjection;
using LLMAssessment.App.ViewModels;
using LLMAssessment.App.Views;
using Microsoft.Extensions.DependencyInjection;

namespace LLMAssessment.App;

public class Application : Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        AppHost.Initialize();
        var services = AppHost.Services;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindow = services.GetRequiredService<MainWindow>();
            mainWindow.DataContext = services.GetRequiredService<MainViewModel>();
            desktop.MainWindow = mainWindow;
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            var mainView = services.GetRequiredService<MainView>();
            mainView.DataContext = services.GetRequiredService<MainViewModel>();
            singleViewPlatform.MainView = mainView;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
