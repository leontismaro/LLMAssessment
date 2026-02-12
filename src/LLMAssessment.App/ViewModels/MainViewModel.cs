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
    private readonly IHomeDataService _homeDataService;
    private bool _isSidebarOpen = true;
    private SessionSummary? _selectedSession;

    public MainViewModel(IHomeDataService homeDataService)
    {
        _homeDataService = homeDataService ?? throw new ArgumentNullException(nameof(homeDataService));

        RecentSessions = [];
        SessionGroups = [];
        Templates = new ObservableCollection<SystemTemplateEntry>(_homeDataService.GetSystemTemplates());
        RefreshSessionCollections();
        SelectedSession = RecentSessions.FirstOrDefault();

        ToggleSidebarCommand = ReactiveCommand.Create(ToggleSidebar);
        CreateSessionCommand = ReactiveCommand.Create<SystemTemplateEntry>(CreateSession);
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
    ///     右侧系统模板入口数据源。
    /// </summary>
    public ObservableCollection<SystemTemplateEntry> Templates { get; }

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
            if (this.RaiseAndSetIfChanged(ref _isSidebarOpen, value))
                this.RaisePropertyChanged(nameof(SidebarToggleText));
        }
    }

    /// <summary>
    ///     侧栏切换按钮文本。
    /// </summary>
    public string SidebarToggleText => IsSidebarOpen ? "收起" : "展开";

    /// <summary>
    ///     切换侧栏展开状态。
    /// </summary>
    public ReactiveCommand<Unit, Unit> ToggleSidebarCommand { get; }

    /// <summary>
    ///     根据模板创建会话。
    /// </summary>
    public ReactiveCommand<SystemTemplateEntry, Unit> CreateSessionCommand { get; }

    /// <summary>
    ///     选中会话。
    /// </summary>
    public ReactiveCommand<SessionSummary, Unit> SelectSessionCommand { get; }

    private void ToggleSidebar()
    {
        IsSidebarOpen = !IsSidebarOpen;
    }

    private void CreateSession(SystemTemplateEntry template)
    {
        ArgumentNullException.ThrowIfNull(template);

        var session = _homeDataService.CreateSessionFromTemplate(template);
        RefreshSessionCollections();
        SelectedSession = session;
    }

    private void SelectSession(SessionSummary session)
    {
        ArgumentNullException.ThrowIfNull(session);
        SelectedSession = session;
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
}
