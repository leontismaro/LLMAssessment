using Android.Content.PM;
using Avalonia;
using Avalonia.Android;
using LLMAssessment.App.DependencyInjection;
using ReactiveUI.Avalonia;
using Application = LLMAssessment.App.Application;

namespace LLMAssessment.Android;

[Activity(
    Label = "LLMAssessment.Android",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/icon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity<Application>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        AppHost.Initialize();

        return base.CustomizeAppBuilder(builder)
            .WithInterFont()
            .UseReactiveUI();
    }
}
