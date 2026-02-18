using LLMAssessment.App.ServiceContracts;
using ReactiveUI;

namespace LLMAssessment.App.ViewModels;

/// <summary>
///     侧栏会话管理项：封装展示摘要与多选状态。
/// </summary>
public sealed class SessionManageItemViewModel : ReactiveObject
{
    private bool _isSelected;

    public SessionManageItemViewModel(SessionSummary summary)
    {
        Summary = summary ?? throw new ArgumentNullException(nameof(summary));
    }

    /// <summary>
    ///     会话摘要。
    /// </summary>
    public SessionSummary Summary { get; }

    /// <summary>
    ///     当前是否选中。
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }
}
