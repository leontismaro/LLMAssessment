using Avalonia.Markup.Xaml;
using LLMAssessment.App.ViewModels;
using ReactiveUI.Avalonia;

namespace LLMAssessment.App.Views.Pages;

public partial class AssessmentPage : ReactiveUserControl<AssessmentRunnerViewModel>
{
    public AssessmentPage()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
