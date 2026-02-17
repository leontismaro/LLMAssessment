using System.Reactive;
using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Enums;
using ReactiveUI;

namespace LLMAssessment.App.ViewModels;

/// <summary>
///     创建测评会话向导（Step0-3）。
/// </summary>
public sealed class CreateSessionWizardViewModel : ViewModelBase
{
    private const int MinQuestionCount = 30;
    private const int MaxQuestionCount = 500;
    private readonly Func<CreateSessionDraft, CancellationToken, Task> _onSubmit;
    private string? _ageInput;
    private string? _background;
    private string? _career;
    private int _currentStep;
    private string? _customStory;
    private bool _focusCareer;
    private bool _focusGrowth;
    private bool _focusRelationship;
    private string? _gender;
    private bool _hasAcceptedDeclaration;
    private bool _isSubmitting;
    private bool _isOpen;
    private int _selectedQuestionCount = 60;
    private WizardOption _selectedLanguage;
    private WizardOption _selectedQuestionStyle;
    private CancellationTokenSource? _submitCts;
    private SystemTemplateEntry? _selectedTemplate;
    private string? _submitErrorMessage;

    public CreateSessionWizardViewModel(Func<CreateSessionDraft, CancellationToken, Task> onSubmit)
    {
        _onSubmit = onSubmit ?? throw new ArgumentNullException(nameof(onSubmit));

        LanguageOptions =
        [
            new WizardOption("zh-CN", "简体中文"),
            new WizardOption("en-US", "English")
        ];

        QuestionStyleOptions =
        [
            new WizardOption(QuestionStyles.Direct, "直接问答"),
            new WizardOption(QuestionStyles.Scenario, "场景式"),
            new WizardOption(QuestionStyles.Abstract, "抽象比喻"),
            new WizardOption(QuestionStyles.Socratic, "苏格拉底式")
        ];

        _selectedLanguage = LanguageOptions[0];
        _selectedQuestionStyle = QuestionStyleOptions[0];

        var canNext = this.WhenAnyValue(
            x => x.IsOpen,
            x => x.CurrentStep,
            x => x.HasAcceptedDeclaration,
            x => x.SelectedLanguage,
            x => x.SelectedQuestionStyle,
            x => x.SelectedQuestionCount,
            x => x.AgeInput,
            CanMoveToNextStep);

        var canPrevious = this.WhenAnyValue(
            x => x.IsOpen,
            x => x.CurrentStep,
            x => x.IsSubmitting,
            (isOpen, step, isSubmitting) => isOpen && !isSubmitting && step > 0);

        var canSubmit = this.WhenAnyValue(
            x => x.IsOpen,
            x => x.CurrentStep,
            x => x.SelectedTemplate,
            x => x.AgeInput,
            x => x.IsSubmitting,
            (isOpen, step, template, ageInput, isSubmitting) =>
                isOpen && !isSubmitting && step == 3 && template is not null && IsAgeInputValid(ageInput));

        NextCommand = ReactiveCommand.Create(NextStep, canNext);
        PreviousCommand = ReactiveCommand.Create(PreviousStep, canPrevious);
        CloseCommand = ReactiveCommand.Create(Close);
        SubmitCommand = ReactiveCommand.CreateFromTask(SubmitAsync, canSubmit);
    }

    /// <summary>
    ///     语言选项。
    /// </summary>
    public IReadOnlyList<WizardOption> LanguageOptions { get; }

    /// <summary>
    ///     题目风格选项。
    /// </summary>
    public IReadOnlyList<WizardOption> QuestionStyleOptions { get; }

    /// <summary>
    ///     是否显示向导面板。
    /// </summary>
    public bool IsOpen
    {
        get => _isOpen;
        private set
        {
            if (_isOpen == value)
                return;

            this.RaiseAndSetIfChanged(ref _isOpen, value);
            RaiseStepFlags();
        }
    }

    /// <summary>
    ///     当前步骤（0-3）。
    /// </summary>
    public int CurrentStep
    {
        get => _currentStep;
        private set
        {
            if (_currentStep == value)
                return;

            this.RaiseAndSetIfChanged(ref _currentStep, value);
            RaiseStepFlags();
        }
    }

    /// <summary>
    ///     当前选中的模板。
    /// </summary>
    public SystemTemplateEntry? SelectedTemplate
    {
        get => _selectedTemplate;
        private set
        {
            if (ReferenceEquals(_selectedTemplate, value))
                return;

            this.RaiseAndSetIfChanged(ref _selectedTemplate, value);
            this.RaisePropertyChanged(nameof(SelectedTemplateTitle));
        }
    }

    /// <summary>
    ///     当前模板标题（无模板时回退）。
    /// </summary>
    public string SelectedTemplateTitle => SelectedTemplate?.DisplayName ?? "未选择模板";

    /// <summary>
    ///     是否已勾选声明。
    /// </summary>
    public bool HasAcceptedDeclaration
    {
        get => _hasAcceptedDeclaration;
        set => this.RaiseAndSetIfChanged(ref _hasAcceptedDeclaration, value);
    }

    /// <summary>
    ///     题量。
    /// </summary>
    public int SelectedQuestionCount
    {
        get => _selectedQuestionCount;
        set
        {
            var normalized = Math.Clamp(value, MinQuestionCount, MaxQuestionCount);
            if (_selectedQuestionCount == normalized)
                return;

            this.RaiseAndSetIfChanged(ref _selectedQuestionCount, normalized);
            this.RaisePropertyChanged(nameof(SelectedQuestionCountSliderValue));
        }
    }

    /// <summary>
    ///     题量滑动条值（用于 Slider 绑定）。
    /// </summary>
    public double SelectedQuestionCountSliderValue
    {
        get => SelectedQuestionCount;
        set => SelectedQuestionCount = (int)Math.Round(value, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    ///     题量最小值。
    /// </summary>
    public int MinimumQuestionCount => MinQuestionCount;

    /// <summary>
    ///     题量最大值。
    /// </summary>
    public int MaximumQuestionCount => MaxQuestionCount;

    /// <summary>
    ///     语言。
    /// </summary>
    public WizardOption SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (value is null)
                return;

            if (EqualityComparer<WizardOption>.Default.Equals(_selectedLanguage, value))
                return;

            this.RaiseAndSetIfChanged(ref _selectedLanguage, value);
            this.RaisePropertyChanged(nameof(SelectedLanguageLabel));
        }
    }

    /// <summary>
    ///     出题风格。
    /// </summary>
    public WizardOption SelectedQuestionStyle
    {
        get => _selectedQuestionStyle;
        set
        {
            if (value is null)
                return;

            if (EqualityComparer<WizardOption>.Default.Equals(_selectedQuestionStyle, value))
                return;

            this.RaiseAndSetIfChanged(ref _selectedQuestionStyle, value);
            this.RaisePropertyChanged(nameof(SelectedQuestionStyleLabel));
        }
    }

    /// <summary>
    ///     年龄输入（可空）。
    /// </summary>
    public string? AgeInput
    {
        get => _ageInput;
        set
        {
            if (string.Equals(_ageInput, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _ageInput, value);
            this.RaisePropertyChanged(nameof(ShowAgeValidationError));
            this.RaisePropertyChanged(nameof(AgeValidationMessage));
        }
    }

    /// <summary>
    ///     性别（可空）。
    /// </summary>
    public string? Gender
    {
        get => _gender;
        set => this.RaiseAndSetIfChanged(ref _gender, value);
    }

    /// <summary>
    ///     职业（可空）。
    /// </summary>
    public string? Career
    {
        get => _career;
        set => this.RaiseAndSetIfChanged(ref _career, value);
    }

    /// <summary>
    ///     背景（可空）。
    /// </summary>
    public string? Background
    {
        get => _background;
        set => this.RaiseAndSetIfChanged(ref _background, value);
    }

    /// <summary>
    ///     印象深刻的心理故事（可空）。
    /// </summary>
    public string? CustomStory
    {
        get => _customStory;
        set => this.RaiseAndSetIfChanged(ref _customStory, value);
    }

    /// <summary>
    ///     关注职场。
    /// </summary>
    public bool FocusCareer
    {
        get => _focusCareer;
        set
        {
            if (_focusCareer == value)
                return;
            this.RaiseAndSetIfChanged(ref _focusCareer, value);
            this.RaisePropertyChanged(nameof(FocusDisplayText));
        }
    }

    /// <summary>
    ///     关注关系。
    /// </summary>
    public bool FocusRelationship
    {
        get => _focusRelationship;
        set
        {
            if (_focusRelationship == value)
                return;
            this.RaiseAndSetIfChanged(ref _focusRelationship, value);
            this.RaisePropertyChanged(nameof(FocusDisplayText));
        }
    }

    /// <summary>
    ///     关注成长。
    /// </summary>
    public bool FocusGrowth
    {
        get => _focusGrowth;
        set
        {
            if (_focusGrowth == value)
                return;
            this.RaiseAndSetIfChanged(ref _focusGrowth, value);
            this.RaisePropertyChanged(nameof(FocusDisplayText));
        }
    }

    /// <summary>
    ///     当前步骤文字。
    /// </summary>
    public string StepDisplayText => $"步骤 {CurrentStep + 1}/4";

    /// <summary>
    ///     Step0。
    /// </summary>
    public bool IsStep0 => IsOpen && CurrentStep == 0;

    /// <summary>
    ///     Step1。
    /// </summary>
    public bool IsStep1 => IsOpen && CurrentStep == 1;

    /// <summary>
    ///     Step2。
    /// </summary>
    public bool IsStep2 => IsOpen && CurrentStep == 2;

    /// <summary>
    ///     Step3。
    /// </summary>
    public bool IsStep3 => IsOpen && CurrentStep == 3;

    /// <summary>
    ///     显示“上一步”按钮。
    /// </summary>
    public bool ShowPreviousButton => IsOpen && CurrentStep > 0;

    /// <summary>
    ///     显示“下一步”按钮。
    /// </summary>
    public bool ShowNextButton => IsOpen && CurrentStep < 3;

    /// <summary>
    ///     显示“开始测评”按钮。
    /// </summary>
    public bool ShowSubmitButton => IsOpen && CurrentStep == 3;

    /// <summary>
    ///     年龄校验提示是否显示。
    /// </summary>
    public bool ShowAgeValidationError => IsStep2 && !IsAgeInputValid(AgeInput);

    /// <summary>
    ///     年龄校验提示文本。
    /// </summary>
    public string AgeValidationMessage => "年龄需为 1 到 120 的整数，或留空。";

    /// <summary>
    ///     是否正在提交。
    /// </summary>
    public bool IsSubmitting
    {
        get => _isSubmitting;
        private set => this.RaiseAndSetIfChanged(ref _isSubmitting, value);
    }

    /// <summary>
    ///     提交失败提示。
    /// </summary>
    public string? SubmitErrorMessage
    {
        get => _submitErrorMessage;
        private set
        {
            if (string.Equals(_submitErrorMessage, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _submitErrorMessage, value);
            this.RaisePropertyChanged(nameof(ShowSubmitErrorMessage));
        }
    }

    /// <summary>
    ///     是否显示提交失败提示。
    /// </summary>
    public bool ShowSubmitErrorMessage => !string.IsNullOrWhiteSpace(SubmitErrorMessage);

    /// <summary>
    ///     关注领域摘要。
    /// </summary>
    public string FocusDisplayText => BuildFocusDisplay();

    /// <summary>
    ///     语言展示文本。
    /// </summary>
    public string SelectedLanguageLabel => SelectedLanguage.Label;

    /// <summary>
    ///     题目风格展示文本。
    /// </summary>
    public string SelectedQuestionStyleLabel => SelectedQuestionStyle.Label;

    /// <summary>
    ///     下一步。
    /// </summary>
    public ReactiveCommand<Unit, Unit> NextCommand { get; }

    /// <summary>
    ///     上一步。
    /// </summary>
    public ReactiveCommand<Unit, Unit> PreviousCommand { get; }

    /// <summary>
    ///     关闭向导。
    /// </summary>
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }

    /// <summary>
    ///     提交并创建会话。
    /// </summary>
    public ReactiveCommand<Unit, Unit> SubmitCommand { get; }

    /// <summary>
    ///     打开向导并初始化输入。
    /// </summary>
    public void Open(SystemTemplateEntry template)
    {
        ArgumentNullException.ThrowIfNull(template);

        ResetForNewTemplate(template);
        IsOpen = true;
        CurrentStep = 0;
    }

    /// <summary>
    ///     关闭向导面板。
    /// </summary>
    public void Dismiss()
    {
        Close();
    }

    private static bool CanMoveToNextStep(
        bool isOpen,
        int currentStep,
        bool hasAcceptedDeclaration,
        WizardOption selectedLanguage,
        WizardOption selectedQuestionStyle,
        int selectedQuestionCount,
        string? ageInput)
    {
        if (!isOpen || currentStep >= 3)
            return false;

        return currentStep switch
        {
            0 => hasAcceptedDeclaration,
            1 => selectedQuestionCount is >= MinQuestionCount and <= MaxQuestionCount &&
                 !string.IsNullOrWhiteSpace(selectedLanguage.Value) &&
                 !string.IsNullOrWhiteSpace(selectedQuestionStyle.Value),
            2 => IsAgeInputValid(ageInput),
            _ => true
        };
    }

    private void NextStep()
    {
        if (CurrentStep < 3)
            CurrentStep++;
    }

    private void PreviousStep()
    {
        if (CurrentStep > 0)
            CurrentStep--;
    }

    private void Close()
    {
        CancelPendingSubmit();
        IsOpen = false;
    }

    private async Task SubmitAsync()
    {
        if (SelectedTemplate is null)
            return;

        if (!TryParseAge(AgeInput, out var age))
            return;

        var config = new AssessmentConfig(
            ResolveTestType(SelectedTemplate.TemplateId),
            SelectedQuestionCount,
            SelectedLanguage.Value,
            SelectedQuestionStyle.Value);

        var profile = new UserProfile(
            age,
            NormalizeText(Gender),
            NormalizeText(Career),
            NormalizeText(Background),
            BuildFocus(),
            NormalizeText(CustomStory));

        CancelPendingSubmit();
        var submitCts = new CancellationTokenSource();
        _submitCts = submitCts;

        IsSubmitting = true;
        SubmitErrorMessage = null;
        try
        {
            await _onSubmit(new CreateSessionDraft(SelectedTemplate, config, profile), submitCts.Token);
            if (!submitCts.IsCancellationRequested)
                Close();
        }
        catch (OperationCanceledException) when (submitCts.IsCancellationRequested)
        {
            // 用户主动关闭向导或切换页面触发取消，不展示错误。
        }
        catch (Exception ex)
        {
            SubmitErrorMessage = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_submitCts, submitCts))
                _submitCts = null;
            submitCts.Dispose();
            IsSubmitting = false;
        }
    }

    private void ResetForNewTemplate(SystemTemplateEntry template)
    {
        CancelPendingSubmit();
        SelectedTemplate = template;
        HasAcceptedDeclaration = false;
        IsSubmitting = false;
        SubmitErrorMessage = null;

        SelectedQuestionCount = 60;
        SelectedLanguage = LanguageOptions[0];
        SelectedQuestionStyle = QuestionStyleOptions[0];

        AgeInput = null;
        Gender = null;
        Career = null;
        Background = null;
        CustomStory = null;
        FocusCareer = false;
        FocusRelationship = false;
        FocusGrowth = false;
    }

    private void RaiseStepFlags()
    {
        this.RaisePropertyChanged(nameof(StepDisplayText));
        this.RaisePropertyChanged(nameof(IsStep0));
        this.RaisePropertyChanged(nameof(IsStep1));
        this.RaisePropertyChanged(nameof(IsStep2));
        this.RaisePropertyChanged(nameof(IsStep3));
        this.RaisePropertyChanged(nameof(ShowPreviousButton));
        this.RaisePropertyChanged(nameof(ShowNextButton));
        this.RaisePropertyChanged(nameof(ShowSubmitButton));
        this.RaisePropertyChanged(nameof(ShowAgeValidationError));
        this.RaisePropertyChanged(nameof(ShowSubmitErrorMessage));
    }

    private ContextFocus BuildFocus()
    {
        var focus = ContextFocus.None;

        if (FocusCareer)
            focus |= ContextFocus.Career;
        if (FocusRelationship)
            focus |= ContextFocus.Relationship;
        if (FocusGrowth)
            focus |= ContextFocus.Growth;

        return focus;
    }

    private string BuildFocusDisplay()
    {
        var focus = new List<string>(3);
        if (FocusCareer) focus.Add("职场");
        if (FocusRelationship) focus.Add("关系");
        if (FocusGrowth) focus.Add("成长");
        return focus.Count == 0 ? "未选择" : string.Join(" / ", focus);
    }

    private static string? NormalizeText(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static bool IsAgeInputValid(string? value)
    {
        return TryParseAge(value, out _);
    }

    private static bool TryParseAge(string? value, out int? age)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            age = null;
            return true;
        }

        if (int.TryParse(value.Trim(), out var parsed) && parsed is >= 1 and <= 120)
        {
            age = parsed;
            return true;
        }

        age = null;
        return false;
    }

    private void CancelPendingSubmit()
    {
        _submitCts?.Cancel();
    }

    private static TestType ResolveTestType(string templateId)
    {
        if (templateId.Contains("MBTI", StringComparison.OrdinalIgnoreCase))
            return TestType.MBTI;
        if (templateId.Contains("BigFive", StringComparison.OrdinalIgnoreCase))
            return TestType.BigFive;
        if (templateId.Contains("Jungian", StringComparison.OrdinalIgnoreCase))
            return TestType.Jungian8Functions;
        return TestType.Custom;
    }
}

/// <summary>
///     下拉选项项。
/// </summary>
public sealed record WizardOption(string Value, string Label);
