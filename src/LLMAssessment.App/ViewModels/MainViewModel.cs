using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reactive;
using Avalonia;
using Avalonia.Styling;
using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Models.Configuration;
using ReactiveUI;

namespace LLMAssessment.App.ViewModels;

/// <summary>
///     主界面视图模型：管理侧栏会话、首页模板入口与顶部状态栏设置。
/// </summary>
public class MainViewModel : ViewModelBase
{
    private enum TopStatusPanel
    {
        None = 0,
        ProviderSettings = 1,
        ThemeSettings = 2,
        AppAbout = 3
    }

    private const int RecentSessionLimit = 4;
    private readonly IAssessmentSessionCoordinator _assessmentSessionCoordinator;
    private readonly IAppSettingsService _appSettingsService;
    private readonly AppAboutInfo _appAboutInfo;
    private readonly IHomeDataService _homeDataService;

    private TopStatusPanel _activeTopStatusPanel = TopStatusPanel.None;
    private SystemTemplateEntry? _activeTemplate;
    private bool _clearAllConfirmArmed;
    private HomeContentMode _currentMode = HomeContentMode.TemplateHub;
    private bool _isDeletingSessions;
    private bool _isSessionManageMode;
    private bool _isSavingProviderSettings;
    private bool _isSidebarOpen = true;
    private string _llmApiKeyInput = string.Empty;
    private string _llmEndpointInput = string.Empty;
    private string _llmModelIdInput = string.Empty;
    private string _llmProviderInput = string.Empty;
    private string _providerSettingsStatusMessage = string.Empty;
    private string _sessionManageStatusMessage = string.Empty;
    private SessionSummary? _selectedSession;
    private AppThemePreference _themePreference = AppThemePreference.FollowSystem;
    private string _themeStatusMessage = string.Empty;
    private bool _useMvpRuntimeInput;

    public MainViewModel(
        IHomeDataService homeDataService,
        ITemplateAuthoringService templateAuthoringService,
        IAssessmentSessionCoordinator assessmentSessionCoordinator,
        IAssessmentResultService assessmentResultService,
        IAppSettingsService appSettingsService)
    {
        _homeDataService = homeDataService ?? throw new ArgumentNullException(nameof(homeDataService));
        _assessmentSessionCoordinator = assessmentSessionCoordinator ??
                                        throw new ArgumentNullException(nameof(assessmentSessionCoordinator));
        ArgumentNullException.ThrowIfNull(assessmentResultService);
        _appSettingsService = appSettingsService ?? throw new ArgumentNullException(nameof(appSettingsService));
        _appAboutInfo = _appSettingsService.GetAppAboutInfo();

        CreateWizard = new CreateSessionWizardViewModel(SubmitCreateSessionAsync);
        CreateTemplateWizard = new CreateTemplateWizardViewModel(
            templateAuthoringService ?? throw new ArgumentNullException(nameof(templateAuthoringService)),
            HandleTemplateCreated);
        AssessmentRunner = new AssessmentRunnerViewModel(
            _assessmentSessionCoordinator,
            assessmentResultService,
            ExitAssessment);

        RecentSessions = [];
        SessionGroups = [];
        ManageSessionItems = [];
        Templates = new ObservableCollection<SystemTemplateEntry>(_homeDataService.GetSystemTemplates());
        UserTemplates = new ObservableCollection<UserTemplateEntry>(_homeDataService.GetUserTemplates());

        LoadSettingsFromStore();

        RefreshSessionCollections();
        SelectedSession = RecentSessions.FirstOrDefault();

        var canSaveProviderSettings = this.WhenAnyValue(
            x => x.LlmProviderInput,
            x => x.LlmModelIdInput,
            x => x.IsSavingProviderSettings,
            x => x.UseMvpRuntimeInput,
            (provider, model, isSaving, useMvpRuntime) =>
                !isSaving &&
                (useMvpRuntime ||
                 (!string.IsNullOrWhiteSpace(provider) && !string.IsNullOrWhiteSpace(model))));

        ToggleSidebarCommand = ReactiveCommand.Create(ToggleSidebar);
        OpenCreateWizardCommand = ReactiveCommand.Create<SystemTemplateEntry>(OpenCreateWizard);
        CreateFromActiveTemplateCommand = ReactiveCommand.Create(CreateFromActiveTemplate, this.WhenAnyValue(x => x.HasActiveTemplate));
        OpenTemplateHubCommand = ReactiveCommand.CreateFromTask(OpenTemplateHubAsync);
        OpenMyTemplatesCommand = ReactiveCommand.CreateFromTask(OpenMyTemplatesAsync);
        OpenCreateTemplateWizardCommand = ReactiveCommand.CreateFromTask(OpenCreateTemplateWizardAsync);
        SelectSessionCommand = ReactiveCommand.Create<SessionSummary>(SelectSession);
        ToggleSessionManageModeCommand = ReactiveCommand.Create(ToggleSessionManageMode);
        DeleteSelectedSessionsCommand = ReactiveCommand.CreateFromTask(DeleteSelectedSessionsAsync);
        ClearAllSessionsCommand = ReactiveCommand.CreateFromTask(ClearAllSessionsAsync);
        ToggleProviderSettingsPanelCommand = ReactiveCommand.Create(() => ToggleTopStatusPanel(TopStatusPanel.ProviderSettings));
        ToggleThemePanelCommand = ReactiveCommand.Create(() => ToggleTopStatusPanel(TopStatusPanel.ThemeSettings));
        ToggleAppAboutPanelCommand = ReactiveCommand.Create(() => ToggleTopStatusPanel(TopStatusPanel.AppAbout));
        SetThemePreferenceCommand = ReactiveCommand.CreateFromTask<string>(SetThemePreferenceAsync);
        SaveProviderSettingsCommand = ReactiveCommand.CreateFromTask(SaveProviderSettingsAsync, canSaveProviderSettings);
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
    ///     左侧会话管理列表数据源（全量可多选）。
    /// </summary>
    public ObservableCollection<SessionManageItemViewModel> ManageSessionItems { get; }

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
    ///     是否处于会话管理模式。
    /// </summary>
    public bool IsSessionManageMode
    {
        get => _isSessionManageMode;
        private set
        {
            if (_isSessionManageMode == value)
                return;

            this.RaiseAndSetIfChanged(ref _isSessionManageMode, value);
            this.RaisePropertyChanged(nameof(IsSessionBrowseMode));
            RaiseSessionManageFlags();
        }
    }

    /// <summary>
    ///     是否处于会话浏览模式。
    /// </summary>
    public bool IsSessionBrowseMode => !IsSessionManageMode;

    /// <summary>
    ///     当前是否正在执行会话删除操作。
    /// </summary>
    public bool IsDeletingSessions
    {
        get => _isDeletingSessions;
        private set
        {
            if (_isDeletingSessions == value)
                return;

            this.RaiseAndSetIfChanged(ref _isDeletingSessions, value);
            RaiseSessionManageFlags();
        }
    }

    /// <summary>
    ///     会话管理状态反馈。
    /// </summary>
    public string SessionManageStatusMessage
    {
        get => _sessionManageStatusMessage;
        private set
        {
            if (string.Equals(_sessionManageStatusMessage, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _sessionManageStatusMessage, value);
            this.RaisePropertyChanged(nameof(HasSessionManageStatusMessage));
        }
    }

    /// <summary>
    ///     是否显示会话管理反馈。
    /// </summary>
    public bool HasSessionManageStatusMessage => !string.IsNullOrWhiteSpace(SessionManageStatusMessage);

    /// <summary>
    ///     当前已选中的会话数量。
    /// </summary>
    public int SelectedManageSessionCount => ManageSessionItems.Count(item => item.IsSelected);

    /// <summary>
    ///     管理按钮文案。
    /// </summary>
    public string SessionManageToggleText => IsSessionManageMode ? "完成管理" : "管理会话";

    /// <summary>
    ///     删除已选按钮文案。
    /// </summary>
    public string DeleteSelectedSessionsText =>
        SelectedManageSessionCount > 0 ? $"删除已选({SelectedManageSessionCount})" : "删除已选";

    /// <summary>
    ///     清空按钮文案。
    /// </summary>
    public string ClearAllSessionsText => _clearAllConfirmArmed ? "再次点击确认清空" : "清空全部";

    /// <summary>
    ///     删除已选按钮是否可用。
    /// </summary>
    public bool CanDeleteSelectedSessions =>
        IsSessionManageMode && !IsDeletingSessions && SelectedManageSessionCount > 0;

    /// <summary>
    ///     清空按钮是否可用。
    /// </summary>
    public bool CanClearAllSessions =>
        IsSessionManageMode && !IsDeletingSessions && ManageSessionItems.Count > 0;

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
    ///     顶部状态栏：供应商输入 Provider。
    /// </summary>
    public string LlmProviderInput
    {
        get => _llmProviderInput;
        set => this.RaiseAndSetIfChanged(ref _llmProviderInput, value);
    }

    /// <summary>
    ///     顶部状态栏：供应商输入 ModelId。
    /// </summary>
    public string LlmModelIdInput
    {
        get => _llmModelIdInput;
        set => this.RaiseAndSetIfChanged(ref _llmModelIdInput, value);
    }

    /// <summary>
    ///     顶部状态栏：供应商输入 ApiKey。
    /// </summary>
    public string LlmApiKeyInput
    {
        get => _llmApiKeyInput;
        set => this.RaiseAndSetIfChanged(ref _llmApiKeyInput, value);
    }

    /// <summary>
    ///     顶部状态栏：供应商输入 Endpoint。
    /// </summary>
    public string LlmEndpointInput
    {
        get => _llmEndpointInput;
        set => this.RaiseAndSetIfChanged(ref _llmEndpointInput, value);
    }

    /// <summary>
    ///     当前是否正在保存供应商配置。
    /// </summary>
    public bool IsSavingProviderSettings
    {
        get => _isSavingProviderSettings;
        private set => this.RaiseAndSetIfChanged(ref _isSavingProviderSettings, value);
    }

    /// <summary>
    ///     是否启用 MVP 本地模式（题目与评分不走真实 LLM）。
    /// </summary>
    public bool UseMvpRuntimeInput
    {
        get => _useMvpRuntimeInput;
        set => this.RaiseAndSetIfChanged(ref _useMvpRuntimeInput, value);
    }

    /// <summary>
    ///     供应商配置保存反馈。
    /// </summary>
    public string ProviderSettingsStatusMessage
    {
        get => _providerSettingsStatusMessage;
        private set
        {
            this.RaiseAndSetIfChanged(ref _providerSettingsStatusMessage, value);
            this.RaisePropertyChanged(nameof(HasProviderSettingsStatusMessage));
        }
    }

    /// <summary>
    ///     是否显示供应商配置反馈。
    /// </summary>
    public bool HasProviderSettingsStatusMessage => !string.IsNullOrWhiteSpace(ProviderSettingsStatusMessage);

    /// <summary>
    ///     当前主题偏好。
    /// </summary>
    public AppThemePreference ThemePreference
    {
        get => _themePreference;
        private set
        {
            if (_themePreference == value)
                return;

            this.RaiseAndSetIfChanged(ref _themePreference, value);
            this.RaisePropertyChanged(nameof(ThemeFollowSystemText));
            this.RaisePropertyChanged(nameof(ThemeLightText));
            this.RaisePropertyChanged(nameof(ThemeDarkText));
            this.RaisePropertyChanged(nameof(CurrentThemeSummary));
        }
    }

    /// <summary>
    ///     主题切换反馈。
    /// </summary>
    public string ThemeStatusMessage
    {
        get => _themeStatusMessage;
        private set
        {
            this.RaiseAndSetIfChanged(ref _themeStatusMessage, value);
            this.RaisePropertyChanged(nameof(HasThemeStatusMessage));
        }
    }

    /// <summary>
    ///     是否显示主题反馈。
    /// </summary>
    public bool HasThemeStatusMessage => !string.IsNullOrWhiteSpace(ThemeStatusMessage);

    /// <summary>
    ///     主题按钮文案：跟随系统。
    /// </summary>
    public string ThemeFollowSystemText =>
        ThemePreference == AppThemePreference.FollowSystem ? "跟随系统 ✓" : "跟随系统";

    /// <summary>
    ///     主题按钮文案：浅色。
    /// </summary>
    public string ThemeLightText =>
        ThemePreference == AppThemePreference.Light ? "浅色 ✓" : "浅色";

    /// <summary>
    ///     主题按钮文案：深色。
    /// </summary>
    public string ThemeDarkText =>
        ThemePreference == AppThemePreference.Dark ? "深色 ✓" : "深色";

    /// <summary>
    ///     主题摘要。
    /// </summary>
    public string CurrentThemeSummary => ThemePreference switch
    {
        AppThemePreference.FollowSystem => "当前主题：跟随系统",
        AppThemePreference.Light => "当前主题：浅色",
        AppThemePreference.Dark => "当前主题：深色",
        _ => "当前主题：跟随系统"
    };

    /// <summary>
    ///     顶部栏：是否展开供应商设置卡片。
    /// </summary>
    public bool IsProviderSettingsPanelOpen => _activeTopStatusPanel == TopStatusPanel.ProviderSettings;

    /// <summary>
    ///     顶部栏：是否展开主题设置卡片。
    /// </summary>
    public bool IsThemePanelOpen => _activeTopStatusPanel == TopStatusPanel.ThemeSettings;

    /// <summary>
    ///     顶部栏：是否展开应用介绍卡片。
    /// </summary>
    public bool IsAppAboutPanelOpen => _activeTopStatusPanel == TopStatusPanel.AppAbout;

    /// <summary>
    ///     顶部栏：是否存在展开中的卡片。
    /// </summary>
    public bool IsAnyTopStatusPanelOpen => _activeTopStatusPanel != TopStatusPanel.None;

    /// <summary>
    ///     应用名称。
    /// </summary>
    public string AppName => _appAboutInfo.Name;

    /// <summary>
    ///     应用版本。
    /// </summary>
    public string AppVersion => _appAboutInfo.Version;

    /// <summary>
    ///     作者信息。
    /// </summary>
    public string AppAuthor => _appAboutInfo.Author;

    /// <summary>
    ///     开源协议。
    /// </summary>
    public string AppLicense => _appAboutInfo.License;

    /// <summary>
    ///     开源仓库地址。
    /// </summary>
    public string AppRepositoryUrl => _appAboutInfo.RepositoryUrl;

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

    /// <summary>
    ///     切换会话管理模式。
    /// </summary>
    public ReactiveCommand<Unit, Unit> ToggleSessionManageModeCommand { get; }

    /// <summary>
    ///     删除已选会话。
    /// </summary>
    public ReactiveCommand<Unit, Unit> DeleteSelectedSessionsCommand { get; }

    /// <summary>
    ///     清空全部会话。
    /// </summary>
    public ReactiveCommand<Unit, Unit> ClearAllSessionsCommand { get; }

    /// <summary>
    ///     切换顶部栏：供应商设置卡片。
    /// </summary>
    public ReactiveCommand<Unit, Unit> ToggleProviderSettingsPanelCommand { get; }

    /// <summary>
    ///     切换顶部栏：主题设置卡片。
    /// </summary>
    public ReactiveCommand<Unit, Unit> ToggleThemePanelCommand { get; }

    /// <summary>
    ///     切换顶部栏：应用介绍卡片。
    /// </summary>
    public ReactiveCommand<Unit, Unit> ToggleAppAboutPanelCommand { get; }

    /// <summary>
    ///     保存供应商配置。
    /// </summary>
    public ReactiveCommand<Unit, Unit> SaveProviderSettingsCommand { get; }

    /// <summary>
    ///     切换主题偏好。
    /// </summary>
    public ReactiveCommand<string, Unit> SetThemePreferenceCommand { get; }

    private void ToggleSidebar()
    {
        IsSidebarOpen = !IsSidebarOpen;
    }

    private void ToggleSessionManageMode()
    {
        if (IsSessionManageMode)
        {
            ExitSessionManageMode();
            return;
        }

        EnterSessionManageMode();
    }

    private void EnterSessionManageMode()
    {
        _clearAllConfirmArmed = false;
        SessionManageStatusMessage = string.Empty;
        RefreshManageSessionItems();
        IsSessionManageMode = true;
    }

    private void ExitSessionManageMode()
    {
        _clearAllConfirmArmed = false;
        SessionManageStatusMessage = string.Empty;
        IsSessionManageMode = false;
        ClearManageSelections();
    }

    private async Task DeleteSelectedSessionsAsync()
    {
        if (!CanDeleteSelectedSessions)
            return;

        var selectedSessionIds = ManageSessionItems
            .Where(item => item.IsSelected)
            .Select(item => item.Summary.SessionId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (selectedSessionIds.Length == 0)
            return;

        var previousSelectedSessionId = SelectedSession?.SessionId;
        _clearAllConfirmArmed = false;
        IsDeletingSessions = true;
        SessionManageStatusMessage = string.Empty;

        try
        {
            var deletedActiveSession = await CompleteActiveSessionIfIncludedAsync(selectedSessionIds);
            _homeDataService.DeleteSessions(selectedSessionIds);

            RefreshSessionCollections();
            RestoreSelectedSession(previousSelectedSessionId);

            if (deletedActiveSession && IsAssessmentMode)
                ExitAssessment();

            SessionManageStatusMessage = $"已删除 {selectedSessionIds.Length} 个会话。";
        }
        catch (Exception ex)
        {
            SessionManageStatusMessage = $"删除失败：{ex.Message}";
        }
        finally
        {
            IsDeletingSessions = false;
        }
    }

    private async Task ClearAllSessionsAsync()
    {
        if (!CanClearAllSessions)
            return;

        if (!_clearAllConfirmArmed)
        {
            _clearAllConfirmArmed = true;
            RaiseSessionManageFlags();
            SessionManageStatusMessage = "再次点击“清空全部”确认删除所有会话。";
            return;
        }

        _clearAllConfirmArmed = false;
        IsDeletingSessions = true;
        SessionManageStatusMessage = string.Empty;

        try
        {
            var deletedActiveSession = await CompleteActiveSessionIfAnyAsync();
            _homeDataService.DeleteAllSessions();

            RefreshSessionCollections();
            SelectedSession = null;

            if (deletedActiveSession && IsAssessmentMode)
                ExitAssessment();

            SessionManageStatusMessage = "已清空全部会话。";
        }
        catch (Exception ex)
        {
            SessionManageStatusMessage = $"清空失败：{ex.Message}";
        }
        finally
        {
            IsDeletingSessions = false;
            RaiseSessionManageFlags();
        }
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

    private async Task OpenTemplateHubAsync()
    {
        await StopAssessmentIfNeededAsync();
        CurrentMode = HomeContentMode.TemplateHub;
        CreateWizard.Dismiss();
        CreateTemplateWizard.StartNew();
    }

    private async Task OpenMyTemplatesAsync()
    {
        await StopAssessmentIfNeededAsync();
        CurrentMode = HomeContentMode.MyTemplates;
        CreateWizard.Dismiss();
        CreateTemplateWizard.StartNew();
    }

    private async Task OpenCreateTemplateWizardAsync()
    {
        await StopAssessmentIfNeededAsync();
        CurrentMode = HomeContentMode.CreateTemplateWizard;
        CreateWizard.Dismiss();
        CreateTemplateWizard.StartNew();
    }

    private void ToggleTopStatusPanel(TopStatusPanel panel)
    {
        _activeTopStatusPanel = _activeTopStatusPanel == panel ? TopStatusPanel.None : panel;
        RaiseTopStatusPanelFlags();
    }

    private async Task SaveProviderSettingsAsync()
    {
        IsSavingProviderSettings = true;
        ProviderSettingsStatusMessage = string.Empty;

        try
        {
            var options = new SystemLlmOptions
            {
                DefaultProvider = LlmProviderInput,
                DefaultModelId = LlmModelIdInput,
                GlobalApiKey = LlmApiKeyInput,
                GlobalEndpoint = LlmEndpointInput,
                UseMvpRuntime = UseMvpRuntimeInput
            };

            await _appSettingsService.SaveSystemLlmOptionsAsync(options);
            var modeText = UseMvpRuntimeInput ? "MVP 本地模式" : "真实 LLM 模式";
            ProviderSettingsStatusMessage = $"已保存，当前运行模式：{modeText}。";
        }
        catch (Exception ex)
        {
            ProviderSettingsStatusMessage = $"保存失败：{ex.Message}";
        }
        finally
        {
            IsSavingProviderSettings = false;
        }
    }

    private async Task SetThemePreferenceAsync(string? preferenceRaw)
    {
        var preference = ParseThemePreference(preferenceRaw);
        ThemeStatusMessage = string.Empty;

        try
        {
            await _appSettingsService.SaveThemePreferenceAsync(preference);
            ThemePreference = preference;
            ApplyThemePreference(preference);
            ThemeStatusMessage = "主题已应用。";
        }
        catch (Exception ex)
        {
            ThemeStatusMessage = $"主题切换失败：{ex.Message}";
        }
    }

    private async Task SubmitCreateSessionAsync(CreateSessionDraft draft, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var useMvpRuntime = _appSettingsService.GetSystemLlmOptions().UseMvpRuntime;
        var effectiveDraft = useMvpRuntime && draft.Config.QuestionCount != 1
            ? draft with
            {
                Config = draft.Config with
                {
                    QuestionCount = 1
                }
            }
            : draft;

        var state = await _assessmentSessionCoordinator
            .StartAsync(effectiveDraft, ct);
        ct.ThrowIfCancellationRequested();

        var session = _homeDataService.CreateSessionFromTemplate(
            effectiveDraft.Template,
            effectiveDraft.Config,
            effectiveDraft.Profile,
            state.SessionId);

        ActiveTemplate = effectiveDraft.Template;

        RefreshSessionCollections();
        SelectedSession = FindSessionById(state.SessionId) ?? session;
        AssessmentRunner.LoadState(state);
        IsSidebarOpen = false;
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

        if (IsSessionManageMode)
            return;

        SelectedSession = session;

        if (_assessmentSessionCoordinator.TryGetState(out var state) &&
            state is not null &&
            string.Equals(state.SessionId, session.SessionId, StringComparison.Ordinal))
        {
            AssessmentRunner.LoadState(state);
            IsSidebarOpen = false;
            CurrentMode = HomeContentMode.Assessment;
        }
    }

    private void LoadSettingsFromStore()
    {
        var systemLlmOptions = _appSettingsService.GetSystemLlmOptions();
        LlmProviderInput = systemLlmOptions.DefaultProvider;
        LlmModelIdInput = systemLlmOptions.DefaultModelId;
        LlmApiKeyInput = systemLlmOptions.GlobalApiKey ?? string.Empty;
        LlmEndpointInput = systemLlmOptions.GlobalEndpoint ?? string.Empty;
        UseMvpRuntimeInput = systemLlmOptions.UseMvpRuntime;

        ThemePreference = _appSettingsService.GetThemePreference();
        ApplyThemePreference(ThemePreference);
    }

    private static AppThemePreference ParseThemePreference(string? value)
    {
        return value switch
        {
            "FollowSystem" => AppThemePreference.FollowSystem,
            "Light" => AppThemePreference.Light,
            "Dark" => AppThemePreference.Dark,
            _ => AppThemePreference.FollowSystem
        };
    }

    private static void ApplyThemePreference(AppThemePreference preference)
    {
        if (Application.Current is null)
            return;

        Application.Current.RequestedThemeVariant = preference switch
        {
            AppThemePreference.Light => ThemeVariant.Light,
            AppThemePreference.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    private void RaiseContentModeFlags()
    {
        this.RaisePropertyChanged(nameof(IsTemplateHubMode));
        this.RaisePropertyChanged(nameof(IsTemplateIntroMode));
        this.RaisePropertyChanged(nameof(IsMyTemplatesMode));
        this.RaisePropertyChanged(nameof(IsCreateTemplateWizardMode));
        this.RaisePropertyChanged(nameof(IsAssessmentMode));
    }

    private void RaiseTopStatusPanelFlags()
    {
        this.RaisePropertyChanged(nameof(IsAnyTopStatusPanelOpen));
        this.RaisePropertyChanged(nameof(IsProviderSettingsPanelOpen));
        this.RaisePropertyChanged(nameof(IsThemePanelOpen));
        this.RaisePropertyChanged(nameof(IsAppAboutPanelOpen));
    }

    private void RaiseSessionManageFlags()
    {
        this.RaisePropertyChanged(nameof(SessionManageToggleText));
        this.RaisePropertyChanged(nameof(DeleteSelectedSessionsText));
        this.RaisePropertyChanged(nameof(ClearAllSessionsText));
        this.RaisePropertyChanged(nameof(SelectedManageSessionCount));
        this.RaisePropertyChanged(nameof(CanDeleteSelectedSessions));
        this.RaisePropertyChanged(nameof(CanClearAllSessions));
    }

    private void RefreshSessionCollections()
    {
        ReplaceWith(RecentSessions, _homeDataService.GetRecentSessions(RecentSessionLimit));
        ReplaceWith(SessionGroups, _homeDataService.GetSessionGroups());
        RefreshManageSessionItems();
    }

    private void RefreshManageSessionItems()
    {
        var selectedSessionIds = ManageSessionItems
            .Where(item => item.IsSelected)
            .Select(item => item.Summary.SessionId)
            .Distinct(StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var item in ManageSessionItems)
            item.PropertyChanged -= OnManageSessionItemPropertyChanged;

        ManageSessionItems.Clear();

        foreach (var session in _homeDataService.GetAllSessions())
        {
            var item = new SessionManageItemViewModel(session)
            {
                IsSelected = selectedSessionIds.Contains(session.SessionId)
            };
            item.PropertyChanged += OnManageSessionItemPropertyChanged;
            ManageSessionItems.Add(item);
        }

        RaiseSessionManageFlags();
    }

    private void ClearManageSelections()
    {
        foreach (var item in ManageSessionItems)
            item.IsSelected = false;

        RaiseSessionManageFlags();
    }

    private async Task<bool> CompleteActiveSessionIfIncludedAsync(IReadOnlyCollection<string> sessionIds)
    {
        if (!_assessmentSessionCoordinator.TryGetState(out var state) || state is null)
            return false;

        if (!sessionIds.Contains(state.SessionId, StringComparer.Ordinal))
            return false;

        await _assessmentSessionCoordinator.CompleteAsync();
        return true;
    }

    private async Task<bool> CompleteActiveSessionIfAnyAsync()
    {
        if (!_assessmentSessionCoordinator.TryGetState(out var state) || state is null)
            return false;

        await _assessmentSessionCoordinator.CompleteAsync();
        return true;
    }

    private void RestoreSelectedSession(string? previousSessionId)
    {
        if (!string.IsNullOrWhiteSpace(previousSessionId))
            SelectedSession = FindSessionById(previousSessionId);

        if (SelectedSession is null)
            SelectedSession = RecentSessions.FirstOrDefault();
    }

    private void OnManageSessionItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.Equals(e.PropertyName, nameof(SessionManageItemViewModel.IsSelected), StringComparison.Ordinal))
            return;

        _clearAllConfirmArmed = false;
        RaiseSessionManageFlags();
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

    private async Task StopAssessmentIfNeededAsync()
    {
        if (!IsAssessmentMode)
            return;

        try
        {
            await _assessmentSessionCoordinator.CompleteAsync();
        }
        catch
        {
            // 导航场景下优先保证界面可切换，清理失败交由后续会话重建兜底。
        }
    }

    private void ExitAssessment()
    {
        CurrentMode = HomeContentMode.TemplateHub;
        CreateWizard.Dismiss();
        CreateTemplateWizard.StartNew();
    }
}
