using Avalonia.Markup.Xaml;
using LLMAssessment.App.ViewModels;
using ReactiveUI.Avalonia;

namespace LLMAssessment.App.Views.Pages;

public partial class CreateTemplatePage : ReactiveUserControl<CreateTemplateWizardViewModel>
{
    public CreateTemplatePage()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
