using Avalonia.Markup.Xaml;
using LLMAssessment.App.ViewModels;
using ReactiveUI.Avalonia;

namespace LLMAssessment.App.Views.Pages;

public partial class HomePage : ReactiveUserControl<MainViewModel>
{
    public HomePage()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
