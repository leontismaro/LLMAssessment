using System.Collections.ObjectModel;
using System.Reactive;
using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.SessionResults;
using ReactiveUI;

namespace LLMAssessment.App.ViewModels;

/// <summary>
///     答题页视图模型：展示当前题目并提交答案。
/// </summary>
public sealed class AssessmentRunnerViewModel : ViewModelBase
{
    private readonly IAssessmentResultService _assessmentResultService;
    private readonly IAssessmentSessionCoordinator _assessmentSessionCoordinator;
    private readonly Action _onExit;
    private int _answeredCount;
    private Question? _currentQuestion;
    private string? _errorMessage;
    private bool _isCompleted;
    private bool _isGeneratingResult;
    private bool _isSubmitting;
    private string _openEndedAnswer = string.Empty;
    private SessionAssessmentResult? _result;
    private string? _resultErrorMessage;
    private string _sessionId = string.Empty;
    private SessionState _status = SessionState.NotStarted;
    private string _templateName = string.Empty;
    private int _targetQuestionCount;

    public AssessmentRunnerViewModel(
        IAssessmentSessionCoordinator assessmentSessionCoordinator,
        IAssessmentResultService assessmentResultService,
        Action onExit)
    {
        _assessmentSessionCoordinator =
            assessmentSessionCoordinator ?? throw new ArgumentNullException(nameof(assessmentSessionCoordinator));
        _assessmentResultService =
            assessmentResultService ?? throw new ArgumentNullException(nameof(assessmentResultService));
        _onExit = onExit ?? throw new ArgumentNullException(nameof(onExit));

        OptionItems = [];
        BlankAnswerItems = [];

        var canSubmit = this.WhenAnyValue(
            x => x.HasCurrentQuestion,
            x => x.IsSubmitting,
            (hasCurrentQuestion, isSubmitting) => hasCurrentQuestion && !isSubmitting);

        SubmitAnswerCommand = ReactiveCommand.CreateFromTask(SubmitAnswerAsync, canSubmit);
        SkipQuestionCommand = ReactiveCommand.CreateFromTask(SkipQuestionAsync, canSubmit);
        ExitCommand = ReactiveCommand.CreateFromTask(ExitAsync);
        SelectSingleOptionCommand = ReactiveCommand.CreateFromTask<ChoiceOptionItem>(SelectSingleOptionAsync, canSubmit);
        GenerateResultCommand = ReactiveCommand.CreateFromTask(GenerateResultAsync, this.WhenAnyValue(
            x => x.CanGenerateResult));
    }

    /// <summary>
    ///     当前会话 ID。
    /// </summary>
    public string SessionId
    {
        get => _sessionId;
        private set
        {
            if (string.Equals(_sessionId, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _sessionId, value);
            this.RaisePropertyChanged(nameof(SessionTitle));
            this.RaisePropertyChanged(nameof(CanGenerateResult));
        }
    }

    /// <summary>
    ///     模板展示名称。
    /// </summary>
    public string TemplateName
    {
        get => _templateName;
        private set => this.RaiseAndSetIfChanged(ref _templateName, value);
    }

    /// <summary>
    ///     当前题目。
    /// </summary>
    public Question? CurrentQuestion
    {
        get => _currentQuestion;
        private set
        {
            if (ReferenceEquals(_currentQuestion, value))
                return;

            this.RaiseAndSetIfChanged(ref _currentQuestion, value);
            RaiseQuestionDerivedProperties();
        }
    }

    /// <summary>
    ///     已答题数。
    /// </summary>
    public int AnsweredCount
    {
        get => _answeredCount;
        private set
        {
            if (_answeredCount == value)
                return;

            this.RaiseAndSetIfChanged(ref _answeredCount, value);
            this.RaisePropertyChanged(nameof(ProgressText));
        }
    }

    /// <summary>
    ///     目标题量。
    /// </summary>
    public int TargetQuestionCount
    {
        get => _targetQuestionCount;
        private set
        {
            if (_targetQuestionCount == value)
                return;

            this.RaiseAndSetIfChanged(ref _targetQuestionCount, value);
            this.RaisePropertyChanged(nameof(ProgressText));
        }
    }

    /// <summary>
    ///     会话状态。
    /// </summary>
    public SessionState Status
    {
        get => _status;
        private set
        {
            if (_status == value)
                return;

            this.RaiseAndSetIfChanged(ref _status, value);
            this.RaisePropertyChanged(nameof(IsCompleted));
            this.RaisePropertyChanged(nameof(StatusText));
            this.RaisePropertyChanged(nameof(HasCurrentQuestion));
            this.RaisePropertyChanged(nameof(ShowSubmitButton));
        }
    }

    /// <summary>
    ///     当前会话是否已结束。
    /// </summary>
    public bool IsCompleted
    {
        get => _isCompleted || Status == SessionState.Completed;
        private set
        {
            if (_isCompleted == value)
                return;

            this.RaiseAndSetIfChanged(ref _isCompleted, value);
            this.RaisePropertyChanged(nameof(IsCompleted));
            this.RaisePropertyChanged(nameof(HasCurrentQuestion));
            this.RaisePropertyChanged(nameof(ShowSubmitButton));
            this.RaisePropertyChanged(nameof(CanGenerateResult));
        }
    }

    /// <summary>
    ///     是否正在提交答案。
    /// </summary>
    public bool IsSubmitting
    {
        get => _isSubmitting;
        private set => this.RaiseAndSetIfChanged(ref _isSubmitting, value);
    }

    /// <summary>
    ///     是否正在生成结果。
    /// </summary>
    public bool IsGeneratingResult
    {
        get => _isGeneratingResult;
        private set
        {
            if (_isGeneratingResult == value)
                return;

            this.RaiseAndSetIfChanged(ref _isGeneratingResult, value);
            this.RaisePropertyChanged(nameof(CanGenerateResult));
        }
    }

    /// <summary>
    ///     提交错误消息。
    /// </summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (string.Equals(_errorMessage, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _errorMessage, value);
            this.RaisePropertyChanged(nameof(ShowErrorMessage));
        }
    }

    /// <summary>
    ///     是否显示错误消息。
    /// </summary>
    public bool ShowErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>
    ///     结果生成错误消息。
    /// </summary>
    public string? ResultErrorMessage
    {
        get => _resultErrorMessage;
        private set
        {
            if (string.Equals(_resultErrorMessage, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _resultErrorMessage, value);
            this.RaisePropertyChanged(nameof(ShowResultErrorMessage));
        }
    }

    /// <summary>
    ///     是否显示结果生成错误消息。
    /// </summary>
    public bool ShowResultErrorMessage => !string.IsNullOrWhiteSpace(ResultErrorMessage);

    /// <summary>
    ///     当前结果数据。
    /// </summary>
    public SessionAssessmentResult? Result
    {
        get => _result;
        private set
        {
            if (ReferenceEquals(_result, value))
                return;

            this.RaiseAndSetIfChanged(ref _result, value);
            this.RaisePropertyChanged(nameof(HasResult));
            this.RaisePropertyChanged(nameof(GenerateResultButtonText));
        }
    }

    /// <summary>
    ///     当前是否已有结果。
    /// </summary>
    public bool HasResult => Result is not null;

    /// <summary>
    ///     是否允许触发结果生成。
    /// </summary>
    public bool CanGenerateResult => IsCompleted && !IsGeneratingResult && !string.IsNullOrWhiteSpace(SessionId);

    /// <summary>
    ///     结果按钮文案。
    /// </summary>
    public string GenerateResultButtonText => HasResult ? "重新生成测评结果" : "生成测评结果";

    /// <summary>
    ///     当前题目的单选/多选选项集合。
    /// </summary>
    public ObservableCollection<ChoiceOptionItem> OptionItems { get; }

    /// <summary>
    ///     填空题输入集合。
    /// </summary>
    public ObservableCollection<BlankAnswerItem> BlankAnswerItems { get; }

    /// <summary>
    ///     开放题输入内容。
    /// </summary>
    public string OpenEndedAnswer
    {
        get => _openEndedAnswer;
        set => this.RaiseAndSetIfChanged(ref _openEndedAnswer, value);
    }

    /// <summary>
    ///     当前是否存在可作答题目。
    /// </summary>
    public bool HasCurrentQuestion => CurrentQuestion is not null && !IsCompleted;

    /// <summary>
    ///     是否显示“提交答案”按钮（单选题自动提交，不显示）。
    /// </summary>
    public bool ShowSubmitButton => HasCurrentQuestion && !IsSingleChoiceType;

    /// <summary>
    ///     是否为单选/量表题。
    /// </summary>
    public bool IsSingleChoiceType =>
        CurrentQuestion?.Type is QuestionType.SingleChoice or QuestionType.LikertScale;

    /// <summary>
    ///     是否为多选题。
    /// </summary>
    public bool IsMultipleChoiceType =>
        CurrentQuestion?.Type == QuestionType.MultipleChoice;

    /// <summary>
    ///     是否为开放题。
    /// </summary>
    public bool IsOpenEndedType =>
        CurrentQuestion?.Type == QuestionType.OpenEnded;

    /// <summary>
    ///     是否为填空题。
    /// </summary>
    public bool IsFillInTheBlankType =>
        CurrentQuestion?.Type == QuestionType.FillInTheBlank;

    /// <summary>
    ///     会话标题。
    /// </summary>
    public string SessionTitle => string.IsNullOrWhiteSpace(SessionId) ? "会话未创建" : $"会话 {SessionId}";

    /// <summary>
    ///     进度文案。
    /// </summary>
    public string ProgressText => $"进度 {AnsweredCount}/{TargetQuestionCount}";

    /// <summary>
    ///     状态文案。
    /// </summary>
    public string StatusText => Status switch
    {
        SessionState.NotStarted => "未开始",
        SessionState.InProgress => "进行中",
        SessionState.Suspended => "已挂起",
        SessionState.Completed => "已完成",
        SessionState.Faulted => "异常中断",
        _ => Status.ToString()
    };

    /// <summary>
    ///     题号文案。
    /// </summary>
    public string QuestionCode => CurrentQuestion?.Id ?? "无题目";

    /// <summary>
    ///     题干文案。
    /// </summary>
    public string QuestionText => CurrentQuestion?.Text ?? "当前会话暂无可作答题目。";

    /// <summary>
    ///     单选选项选择命令。
    /// </summary>
    public ReactiveCommand<ChoiceOptionItem, Unit> SelectSingleOptionCommand { get; }

    /// <summary>
    ///     提交答案命令。
    /// </summary>
    public ReactiveCommand<Unit, Unit> SubmitAnswerCommand { get; }

    /// <summary>
    ///     跳过当前题命令（按空答案提交）。
    /// </summary>
    public ReactiveCommand<Unit, Unit> SkipQuestionCommand { get; }

    /// <summary>
    ///     退出答题页。
    /// </summary>
    public ReactiveCommand<Unit, Unit> ExitCommand { get; }

    /// <summary>
    ///     生成并展示会话结果。
    /// </summary>
    public ReactiveCommand<Unit, Unit> GenerateResultCommand { get; }

    /// <summary>
    ///     装载会话状态。
    /// </summary>
    public void LoadState(AssessmentSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var previousSessionId = SessionId;
        SessionId = state.SessionId;
        TemplateName = state.TemplateName;
        AnsweredCount = state.AnsweredCount;
        TargetQuestionCount = state.TargetQuestionCount;
        Status = state.Status;
        IsCompleted = state.IsCompleted;
        ErrorMessage = null;

        if (!string.Equals(previousSessionId, state.SessionId, StringComparison.Ordinal) || !state.IsCompleted)
        {
            Result = null;
            ResultErrorMessage = null;
        }

        ApplyQuestion(state.CurrentQuestion);
    }

    private void ApplyQuestion(Question? question)
    {
        CurrentQuestion = question;
        OpenEndedAnswer = string.Empty;
        OptionItems.Clear();
        BlankAnswerItems.Clear();

        if (question is null)
            return;

        if (question.Type is QuestionType.SingleChoice or QuestionType.LikertScale or QuestionType.MultipleChoice)
        {
            foreach (var option in question.Options)
                OptionItems.Add(new ChoiceOptionItem(option.Id, option.Text));
        }

        if (question.Type == QuestionType.FillInTheBlank)
        {
            var slotCount = question.ExpectedSlotCount.GetValueOrDefault(1);
            if (slotCount <= 0)
                slotCount = 1;

            for (var i = 1; i <= slotCount; i++)
                BlankAnswerItems.Add(new BlankAnswerItem(i));
        }
    }

    private void RaiseQuestionDerivedProperties()
    {
        this.RaisePropertyChanged(nameof(HasCurrentQuestion));
        this.RaisePropertyChanged(nameof(IsSingleChoiceType));
        this.RaisePropertyChanged(nameof(IsMultipleChoiceType));
        this.RaisePropertyChanged(nameof(IsOpenEndedType));
        this.RaisePropertyChanged(nameof(IsFillInTheBlankType));
        this.RaisePropertyChanged(nameof(ShowSubmitButton));
        this.RaisePropertyChanged(nameof(QuestionCode));
        this.RaisePropertyChanged(nameof(QuestionText));
    }

    private async Task SelectSingleOptionAsync(ChoiceOptionItem? item)
    {
        if (item is null || !IsSingleChoiceType || IsSubmitting || !HasCurrentQuestion)
            return;

        foreach (var option in OptionItems)
            option.IsSelected = ReferenceEquals(option, item);

        await SubmitInternalAsync(BuildSingleChoiceAnswerValues());
    }

    private async Task SubmitAnswerAsync()
    {
        await SubmitInternalAsync(BuildAnswerValues());
    }

    private async Task SkipQuestionAsync()
    {
        await SubmitInternalAsync(Array.Empty<string>());
    }

    private async Task SubmitInternalAsync(IReadOnlyList<string> values)
    {
        if (!HasCurrentQuestion || string.IsNullOrWhiteSpace(SessionId))
            return;

        IsSubmitting = true;
        ErrorMessage = null;
        try
        {
            var state = await _assessmentSessionCoordinator
                .SubmitAnswerAsync(values);
            LoadState(state);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    private IReadOnlyList<string> BuildAnswerValues()
    {
        if (CurrentQuestion is null)
            return Array.Empty<string>();

        return CurrentQuestion.Type switch
        {
            QuestionType.SingleChoice or QuestionType.LikertScale =>
                BuildSingleChoiceAnswerValues(),
            QuestionType.MultipleChoice =>
                OptionItems.Where(option => option.IsSelected).Select(option => option.Id).ToArray(),
            QuestionType.OpenEnded =>
                string.IsNullOrWhiteSpace(OpenEndedAnswer)
                    ? Array.Empty<string>()
                    : [OpenEndedAnswer.Trim()],
            QuestionType.FillInTheBlank =>
                BuildFillInTheBlankAnswerValues(),
            _ => Array.Empty<string>()
        };
    }

    private IReadOnlyList<string> BuildSingleChoiceAnswerValues()
    {
        var selected = OptionItems.FirstOrDefault(option => option.IsSelected);
        return selected is null ? Array.Empty<string>() : [selected.Id];
    }

    private IReadOnlyList<string> BuildFillInTheBlankAnswerValues()
    {
        if (BlankAnswerItems.Count == 0)
            return Array.Empty<string>();

        var values = BlankAnswerItems.Select(item => item.Text ?? string.Empty).ToArray();
        return values.All(string.IsNullOrWhiteSpace) ? Array.Empty<string>() : values;
    }

    private async Task ExitAsync()
    {
        if (!string.IsNullOrWhiteSpace(SessionId))
            await _assessmentSessionCoordinator.CompleteAsync();

        _onExit();
    }

    private async Task GenerateResultAsync()
    {
        if (!CanGenerateResult)
            return;

        IsGeneratingResult = true;
        ResultErrorMessage = null;

        try
        {
            var result = await _assessmentResultService
                .GetOrGenerateAsync(SessionId, HasResult);
            Result = result;
        }
        catch (Exception ex)
        {
            ResultErrorMessage = ex.Message;
        }
        finally
        {
            IsGeneratingResult = false;
        }
    }
}

/// <summary>
///     题目选项项。
/// </summary>
public sealed class ChoiceOptionItem : ReactiveObject
{
    private bool _isSelected;

    public ChoiceOptionItem(string id, string text)
    {
        Id = id;
        Text = text;
    }

    public string Id { get; }
    public string Text { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }
}

/// <summary>
///     填空输入项。
/// </summary>
public sealed class BlankAnswerItem : ReactiveObject
{
    private string _text = string.Empty;

    public BlankAnswerItem(int index)
    {
        Index = index;
    }

    public int Index { get; }

    public string Text
    {
        get => _text;
        set => this.RaiseAndSetIfChanged(ref _text, value);
    }
}
