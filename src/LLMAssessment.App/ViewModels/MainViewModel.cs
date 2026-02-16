using System.Collections.ObjectModel;
using System.Reactive;
using LLMAssessment.App.ServiceContracts;
using ReactiveUI;

namespace LLMAssessment.App.ViewModels;

/// <summary>
///     主界面视图模型：管理侧栏会话与首页模板入口。
/// </summary>
public class MainViewModel : ViewModelBase
{
    private const int RecentSessionLimit = 4;
    private readonly IAssessmentSessionCoordinator _assessmentSessionCoordinator;
    private readonly IHomeDataService _homeDataService;
    private SystemTemplateEntry? _activeTemplate;
    private HomeContentMode _currentMode = HomeContentMode.TemplateHub;
    private bool _isSidebarOpen = true;
    private SessionSummary? _selectedSession;

    public MainViewModel(
        IHomeDataService homeDataService,
        ITemplateAuthoringService templateAuthoringService,
        IAssessmentSessionCoordinator assessmentSessionCoordinator)
    {
        _homeDataService = homeDataService ?? throw new ArgumentNullException(nameof(homeDataService));
        _assessmentSessionCoordinator = assessmentSessionCoordinator ??
                                        throw new ArgumentNullException(nameof(assessmentSessionCoordinator));
        CreateWizard = new CreateSessionWizardViewModel(SubmitCreateSessionAsync);
        CreateTemplateWizard = new CreateTemplateWizardViewModel(
            templateAuthoringService ?? throw new ArgumentNullException(nameof(templateAuthoringService)),
            HandleTemplateCreated);
        AssessmentRunner = new AssessmentRunnerViewModel(_assessmentSessionCoordinator, ExitAssessment);

        RecentSessions = [];
        SessionGroups = [];
        Templates = new ObservableCollection<SystemTemplateEntry>(_homeDataService.GetSystemTemplates());
        UserTemplates = new ObservableCollection<UserTemplateEntry>(_homeDataService.GetUserTemplates());

        RefreshSessionCollections();
        SelectedSession = RecentSessions.FirstOrDefault();

        ToggleSidebarCommand = ReactiveCommand.Create(ToggleSidebar);
        OpenCreateWizardCommand = ReactiveCommand.Create<SystemTemplateEntry>(OpenCreateWizard);
        CreateFromActiveTemplateCommand = ReactiveCommand.Create(CreateFromActiveTemplate, this.WhenAnyValue(x => x.HasActiveTemplate));
        OpenTemplateHubCommand = ReactiveCommand.Create(OpenTemplateHub);
        OpenMyTemplatesCommand = ReactiveCommand.Create(OpenMyTemplates);
        OpenCreateTemplateWizardCommand = ReactiveCommand.Create(OpenCreateTemplateWizard);
        SelectSessionCommand = ReactiveCommand.Create<SessionSummary>(SelectSession);
    }

    /// <summary>
    ///     左侧最近会话列表数据源。
    /// </summary>
    public ObservableCollection<SessionSummary> RecentSessions { get; }

    /// <summary>
    ///     左侧按模板分组后的会话列表数据源。
    /// </summary>
    public ObservableCollection<TemplateSessionGroup> SessionGroups { get; }

    /// <summary>
    ///     首页系统模板入口数据源。
    /// </summary>
    public ObservableCollection<SystemTemplateEntry> Templates { get; }

    /// <summary>
    ///     首页用户模板入口数据源。
    /// </summary>
    public ObservableCollection<UserTemplateEntry> UserTemplates { get; }

    /// <summary>
    ///     创建会话向导状态。
    /// </summary>
    public CreateSessionWizardViewModel CreateWizard { get; }

    /// <summary>
    ///     创建模板向导状态。
    /// </summary>
    public CreateTemplateWizardViewModel CreateTemplateWizard { get; }

    /// <summary>
    ///     答题页运行状态。
    /// </summary>
    public AssessmentRunnerViewModel AssessmentRunner { get; }

    /// <summary>
    ///     当前主内容模式。
    /// </summary>
    public HomeContentMode CurrentMode
    {
        get => _currentMode;
        private set
        {
            if (_currentMode == value)
                return;

            this.RaiseAndSetIfChanged(ref _currentMode, value);
            RaiseContentModeFlags();
        }
    }

    /// <summary>
    ///     当前选中的系统模板。
    /// </summary>
    public SystemTemplateEntry? ActiveTemplate
    {
        get => _activeTemplate;
        private set
        {
            if (ReferenceEquals(_activeTemplate, value))
                return;

            this.RaiseAndSetIfChanged(ref _activeTemplate, value);
            this.RaisePropertyChanged(nameof(HasActiveTemplate));
            this.RaisePropertyChanged(nameof(ActiveTemplateTitle));
            this.RaisePropertyChanged(nameof(ActiveTemplateDescription));
        }
    }

    /// <summary>
    ///     当前选中的会话。
    /// </summary>
    public SessionSummary? SelectedSession
    {
        get => _selectedSession;
        set => this.RaiseAndSetIfChanged(ref _selectedSession, value);
    }

    /// <summary>
    ///     侧栏是否展开。
    /// </summary>
    public bool IsSidebarOpen
    {
        get => _isSidebarOpen;
        set
        {
            if (_isSidebarOpen == value)
                return;

            this.RaiseAndSetIfChanged(ref _isSidebarOpen, value);
            this.RaisePropertyChanged(nameof(SidebarToggleText));
        }
    }

    /// <summary>
    ///     侧栏切换按钮文本。
    /// </summary>
    public string SidebarToggleText => IsSidebarOpen ? "收起" : "展开";

    /// <summary>
    ///     是否处于系统模板中心。
    /// </summary>
    public bool IsTemplateHubMode => CurrentMode == HomeContentMode.TemplateHub;

    /// <summary>
    ///     是否处于模板介绍页。
    /// </summary>
    public bool IsTemplateIntroMode => CurrentMode == HomeContentMode.TemplateIntro;

    /// <summary>
    ///     是否处于我的模板页。
    /// </summary>
    public bool IsMyTemplatesMode => CurrentMode == HomeContentMode.MyTemplates;

    /// <summary>
    ///     是否处于创建模板引导页。
    /// </summary>
    public bool IsCreateTemplateWizardMode => CurrentMode == HomeContentMode.CreateTemplateWizard;

    /// <summary>
    ///     是否处于答题页。
    /// </summary>
    public bool IsAssessmentMode => CurrentMode == HomeContentMode.Assessment;

    /// <summary>
    ///     当前是否有选中的模板。
    /// </summary>
    public bool HasActiveTemplate => ActiveTemplate is not null;

    /// <summary>
    ///     当前模板标题。
    /// </summary>
    public string ActiveTemplateTitle => ActiveTemplate?.DisplayName ?? "未选择模板";

    /// <summary>
    ///     当前模板描述。
    /// </summary>
    public string ActiveTemplateDescription =>
        ActiveTemplate?.Description ?? "请先在模板中心选择一个系统模板。";

    /// <summary>
    ///     切换侧栏展开状态。
    /// </summary>
    public ReactiveCommand<Unit, Unit> ToggleSidebarCommand { get; }

    /// <summary>
    ///     打开创建会话向导。
    /// </summary>
    public ReactiveCommand<SystemTemplateEntry, Unit> OpenCreateWizardCommand { get; }

    /// <summary>
    ///     用当前模板打开创建会话向导。
    /// </summary>
    public ReactiveCommand<Unit, Unit> CreateFromActiveTemplateCommand { get; }

    /// <summary>
    ///     返回系统模板中心。
    /// </summary>
    public ReactiveCommand<Unit, Unit> OpenTemplateHubCommand { get; }

    /// <summary>
    ///     打开我的模板列表。
    /// </summary>
    public ReactiveCommand<Unit, Unit> OpenMyTemplatesCommand { get; }

    /// <summary>
    ///     打开创建模板引导页。
    /// </summary>
    public ReactiveCommand<Unit, Unit> OpenCreateTemplateWizardCommand { get; }

    /// <summary>
    ///     选中会话。
    /// </summary>
    public ReactiveCommand<SessionSummary, Unit> SelectSessionCommand { get; }

    private void ToggleSidebar()
    {
        IsSidebarOpen = !IsSidebarOpen;
    }

    private void OpenCreateWizard(SystemTemplateEntry template)
    {
        ArgumentNullException.ThrowIfNull(template);

        ActiveTemplate = template;
        CurrentMode = HomeContentMode.TemplateIntro;
        CreateWizard.Open(template);
    }

    private void CreateFromActiveTemplate()
    {
        if (ActiveTemplate is null)
            return;

        OpenCreateWizard(ActiveTemplate);
    }

    private void OpenTemplateHub()
    {
        CurrentMode = HomeContentMode.TemplateHub;
        CreateWizard.Dismiss();
        CreateTemplateWizard.StartNew();
    }

    private void OpenMyTemplates()
    {
        CurrentMode = HomeContentMode.MyTemplates;
        CreateWizard.Dismiss();
        CreateTemplateWizard.StartNew();
    }

    private void OpenCreateTemplateWizard()
    {
        CurrentMode = HomeContentMode.CreateTemplateWizard;
        CreateWizard.Dismiss();
        CreateTemplateWizard.StartNew();
    }

    private async Task SubmitCreateSessionAsync(CreateSessionDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var state = await _assessmentSessionCoordinator
            .StartAsync(draft);

        var session = _homeDataService.CreateSessionFromTemplate(
            draft.Template,
            draft.Config,
            draft.Profile,
            state.SessionId);

        ActiveTemplate = draft.Template;

        RefreshSessionCollections();
        SelectedSession = FindSessionById(state.SessionId) ?? session;
        AssessmentRunner.LoadState(state);
        CurrentMode = HomeContentMode.Assessment;
    }

    private void HandleTemplateCreated(TemplateCreationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        // 创建成功后直接从持久层回读，避免界面与数据库状态不一致。
        ReplaceWith(UserTemplates, _homeDataService.GetUserTemplates());
        CurrentMode = HomeContentMode.MyTemplates;
    }

    private void SelectSession(SessionSummary session)
    {
        ArgumentNullException.ThrowIfNull(session);
        SelectedSession = session;

        if (_assessmentSessionCoordinator.TryGetState(out var state) &&
            state is not null &&
            string.Equals(state.SessionId, session.SessionId, StringComparison.Ordinal))
        {
            AssessmentRunner.LoadState(state);
            CurrentMode = HomeContentMode.Assessment;
        }
    }

    private void RaiseContentModeFlags()
    {
        this.RaisePropertyChanged(nameof(IsTemplateHubMode));
        this.RaisePropertyChanged(nameof(IsTemplateIntroMode));
        this.RaisePropertyChanged(nameof(IsMyTemplatesMode));
        this.RaisePropertyChanged(nameof(IsCreateTemplateWizardMode));
        this.RaisePropertyChanged(nameof(IsAssessmentMode));
    }

    private void RefreshSessionCollections()
    {
        ReplaceWith(RecentSessions, _homeDataService.GetRecentSessions(RecentSessionLimit));
        ReplaceWith(SessionGroups, _homeDataService.GetSessionGroups());
    }

    private static void ReplaceWith<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source)
            target.Add(item);
    }

    private SessionSummary? FindSessionById(string sessionId)
    {
        return RecentSessions.FirstOrDefault(session =>
            string.Equals(session.SessionId, sessionId, StringComparison.Ordinal));
    }

    private void ExitAssessment()
    {
        CurrentMode = HomeContentMode.TemplateIntro;
    }
}
