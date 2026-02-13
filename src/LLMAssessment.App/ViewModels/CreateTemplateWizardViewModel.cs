using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Linq;
using LLMAssessment.App.ServiceContracts;
using ReactiveUI;

namespace LLMAssessment.App.ViewModels;

/// <summary>
///     创建用户模板向导视图模型。
/// </summary>
public sealed class CreateTemplateWizardViewModel : ViewModelBase
{
    private const int LastStepIndex = 3;
    private readonly Action<TemplateCreationResult> _onCreated;
    private readonly Dictionary<EditablePoleItem, string?> _poleIdSnapshot = [];
    private readonly ObservableCollection<string> _poleIdOptionsBacking;
    private readonly ITemplateAuthoringService _templateAuthoringService;
    private int _currentStep;
    private string? _displayName;
    private string? _errorMessage;
    private bool _isSynchronizingStructure;
    private bool _isPublished = true;
    private bool _isSubmitting;
    private string _instructions = string.Empty;
    private string _promptContent = string.Empty;
    private int _structureRevision;
    private string? _successMessage;
    private string _targetDescription = string.Empty;

    public CreateTemplateWizardViewModel(
        ITemplateAuthoringService templateAuthoringService,
        Action<TemplateCreationResult> onCreated)
    {
        _templateAuthoringService = templateAuthoringService ?? throw new ArgumentNullException(nameof(templateAuthoringService));
        _onCreated = onCreated ?? throw new ArgumentNullException(nameof(onCreated));

        PoleRows = [];
        RuleRows = [];
        _poleIdOptionsBacking = [];
        PoleIdOptions = new ReadOnlyObservableCollection<string>(_poleIdOptionsBacking);

        var canPrevious = this.WhenAnyValue(
            x => x.IsSubmitting,
            x => x.CurrentStep,
            (isSubmitting, currentStep) => !isSubmitting && currentStep > 0);

        var canNext = this.WhenAnyValue(
            x => x.IsSubmitting,
            x => x.CurrentStep,
            x => x.DisplayName,
            x => x.TargetDescription,
            x => x.Instructions,
            x => x.PromptContent,
            x => x.StructureRevision,
            (_, _, _, _, _, _, _) => CanMoveNext());

        var canSubmit = this.WhenAnyValue(
            x => x.IsSubmitting,
            x => x.CurrentStep,
            x => x.DisplayName,
            x => x.TargetDescription,
            x => x.Instructions,
            x => x.PromptContent,
            x => x.StructureRevision,
            (_, _, _, _, _, _, _) => CanSubmit());

        var canEditCollection = this.WhenAnyValue(x => x.CanEdit);

        PreviousCommand = ReactiveCommand.Create(PreviousStep, canPrevious);
        NextCommand = ReactiveCommand.Create(NextStep, canNext);
        SubmitCommand = ReactiveCommand.CreateFromTask(SubmitAsync, canSubmit);
        ResetCommand = ReactiveCommand.Create(StartNew, canEditCollection);

        AddPoleCommand = ReactiveCommand.Create(AddPoleRow, canEditCollection);
        RemovePoleCommand = ReactiveCommand.Create<EditablePoleItem>(RemovePoleRow, canEditCollection);
        AddRuleCommand = ReactiveCommand.Create(AddRuleRow, canEditCollection);
        RemoveRuleCommand = ReactiveCommand.Create<EditableRuleItem>(RemoveRuleRow, canEditCollection);

        StartNew();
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
    ///     模板名称。
    /// </summary>
    public string? DisplayName
    {
        get => _displayName;
        set
        {
            if (string.Equals(_displayName, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _displayName, value);
            this.RaisePropertyChanged(nameof(GeneratedAssessmentId));
            this.RaisePropertyChanged(nameof(GeneratedPromptKey));
        }
    }

    /// <summary>
    ///     模板目标（映射 Assessment.Description）。
    /// </summary>
    public string TargetDescription
    {
        get => _targetDescription;
        set => this.RaiseAndSetIfChanged(ref _targetDescription, value);
    }

    /// <summary>
    ///     作答指导（映射 Assessment.Instructions）。
    /// </summary>
    public string Instructions
    {
        get => _instructions;
        set => this.RaiseAndSetIfChanged(ref _instructions, value);
    }

    /// <summary>
    ///     Prompt 正文。
    /// </summary>
    public string PromptContent
    {
        get => _promptContent;
        set => this.RaiseAndSetIfChanged(ref _promptContent, value);
    }

    /// <summary>
    ///     是否立即发布。
    /// </summary>
    public bool IsPublished
    {
        get => _isPublished;
        set => this.RaiseAndSetIfChanged(ref _isPublished, value);
    }

    /// <summary>
    ///     极点行集合。
    /// </summary>
    public ObservableCollection<EditablePoleItem> PoleRows { get; }

    /// <summary>
    ///     维度规则行集合。
    /// </summary>
    public ObservableCollection<EditableRuleItem> RuleRows { get; }

    /// <summary>
    ///     可选极点 ID 列表。
    /// </summary>
    public ReadOnlyObservableCollection<string> PoleIdOptions { get; }

    /// <summary>
    ///     结构变更版本号（用于触发命令可用状态刷新）。
    /// </summary>
    public int StructureRevision => _structureRevision;

    /// <summary>
    ///     自动生成的模板 ID。
    /// </summary>
    public string GeneratedAssessmentId => BuildGeneratedAssessmentId();

    /// <summary>
    ///     自动版本号。
    /// </summary>
    public string GeneratedVersion => "1.0.0";

    /// <summary>
    ///     自动生成的 Prompt Key。
    /// </summary>
    public string GeneratedPromptKey => $"{GeneratedAssessmentId}_PROMPT";

    /// <summary>
    ///     自动 Prompt 版本。
    /// </summary>
    public string GeneratedPromptVersion => GeneratedVersion;

    /// <summary>
    ///     结构摘要。
    /// </summary>
    public string StructureSummary => $"极点 {PoleRows.Count} 个，规则 {RuleRows.Count} 条";

    /// <summary>
    ///     单极累计规则说明。
    /// </summary>
    public string SinglePoleRuleHint => "单极累计：仅统计正极得分，不进行正负抵消（negativeId = null）。";

    /// <summary>
    ///     错误提示。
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
    ///     成功提示。
    /// </summary>
    public string? SuccessMessage
    {
        get => _successMessage;
        private set
        {
            if (string.Equals(_successMessage, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _successMessage, value);
            this.RaisePropertyChanged(nameof(ShowSuccessMessage));
        }
    }

    /// <summary>
    ///     是否正在提交。
    /// </summary>
    public bool IsSubmitting
    {
        get => _isSubmitting;
        private set
        {
            if (_isSubmitting == value)
                return;

            this.RaiseAndSetIfChanged(ref _isSubmitting, value);
            this.RaisePropertyChanged(nameof(CanEdit));
        }
    }

    /// <summary>
    ///     是否允许编辑。
    /// </summary>
    public bool CanEdit => !IsSubmitting;

    /// <summary>
    ///     是否显示错误提示。
    /// </summary>
    public bool ShowErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>
    ///     是否显示成功提示。
    /// </summary>
    public bool ShowSuccessMessage => !string.IsNullOrWhiteSpace(SuccessMessage);

    /// <summary>
    ///     是否为 Step1（基础信息）。
    /// </summary>
    public bool IsStep1 => CurrentStep == 0;

    /// <summary>
    ///     是否为 Step2（结构定义）。
    /// </summary>
    public bool IsStep2 => CurrentStep == 1;

    /// <summary>
    ///     是否为 Step3（Prompt）。
    /// </summary>
    public bool IsStep3 => CurrentStep == 2;

    /// <summary>
    ///     是否为 Step4（确认）。
    /// </summary>
    public bool IsStep4 => CurrentStep == 3;

    /// <summary>
    ///     步骤显示文本。
    /// </summary>
    public string StepDisplayText => $"步骤 {CurrentStep + 1}/4";

    /// <summary>
    ///     显示“上一步”按钮。
    /// </summary>
    public bool ShowPreviousButton => CurrentStep > 0;

    /// <summary>
    ///     显示“下一步”按钮。
    /// </summary>
    public bool ShowNextButton => CurrentStep < LastStepIndex;

    /// <summary>
    ///     显示“提交模板”按钮。
    /// </summary>
    public bool ShowSubmitButton => CurrentStep == LastStepIndex;

    /// <summary>
    ///     上一步。
    /// </summary>
    public ReactiveCommand<Unit, Unit> PreviousCommand { get; }

    /// <summary>
    ///     下一步。
    /// </summary>
    public ReactiveCommand<Unit, Unit> NextCommand { get; }

    /// <summary>
    ///     提交创建。
    /// </summary>
    public ReactiveCommand<Unit, Unit> SubmitCommand { get; }

    /// <summary>
    ///     重置表单。
    /// </summary>
    public ReactiveCommand<Unit, Unit> ResetCommand { get; }

    /// <summary>
    ///     新增极点行。
    /// </summary>
    public ReactiveCommand<Unit, Unit> AddPoleCommand { get; }

    /// <summary>
    ///     删除极点行。
    /// </summary>
    public ReactiveCommand<EditablePoleItem, Unit> RemovePoleCommand { get; }

    /// <summary>
    ///     新增规则行。
    /// </summary>
    public ReactiveCommand<Unit, Unit> AddRuleCommand { get; }

    /// <summary>
    ///     删除规则行。
    /// </summary>
    public ReactiveCommand<EditableRuleItem, Unit> RemoveRuleCommand { get; }

    /// <summary>
    ///     打开新建表单。
    /// </summary>
    public void StartNew()
    {
        CurrentStep = 0;

        DisplayName = null;
        TargetDescription = string.Empty;
        Instructions = "请根据用户回答逐步提问，避免诱导性措辞，结果解释应中立。";
        PromptContent = "你是心理测评助手。请依据模板维度循序提问并保持尊重与中立。";
        IsPublished = true;

        ClearPoleRows();
        AddPoleRow("E", "外向", "偏好外部互动");
        AddPoleRow("I", "内向", "偏好独处与内省");

        ClearRuleRows();
        AddRuleRow("EI", "E", RuleMode.Bipolar, "I");

        ErrorMessage = null;
        SuccessMessage = null;

        RaiseStructureDerivedProperties();
    }

    private bool CanMoveNext()
    {
        if (IsSubmitting || CurrentStep >= LastStepIndex)
            return false;

        return CurrentStep switch
        {
            0 => ValidateStep1(out _),
            1 => ValidateStep2(out _),
            2 => ValidateStep3(out _),
            _ => true
        };
    }

    private bool CanSubmit()
    {
        if (IsSubmitting || CurrentStep != LastStepIndex)
            return false;

        return ValidateAll(out _);
    }

    private void PreviousStep()
    {
        if (CurrentStep > 0)
            CurrentStep--;
    }

    private void NextStep()
    {
        if (CurrentStep >= LastStepIndex)
            return;

        if (!ValidateCurrentStep(out var message))
        {
            ErrorMessage = message;
            return;
        }

        ErrorMessage = null;
        CurrentStep++;
    }

    private async Task SubmitAsync()
    {
        if (IsSubmitting)
            return;

        if (!ValidateAll(out var message))
        {
            ErrorMessage = message;
            return;
        }

        ErrorMessage = null;
        SuccessMessage = null;
        IsSubmitting = true;

        try
        {
            var draft = new CreateTemplateDraft(
                Require(DisplayName),
                Require(TargetDescription),
                Require(Instructions),
                BuildPoleDrafts(),
                BuildRuleDrafts(),
                Require(PromptContent),
                IsPublished);

            var result = await _templateAuthoringService.CreateTemplateAsync(draft).ConfigureAwait(false);
            SuccessMessage = $"模板创建成功：{result.DisplayName} ({result.AssessmentId} / v{result.Version})";
            _onCreated(result);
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

    private bool ValidateCurrentStep(out string message)
    {
        return CurrentStep switch
        {
            0 => ValidateStep1(out message),
            1 => ValidateStep2(out message),
            2 => ValidateStep3(out message),
            3 => ValidateStep4(out message),
            _ => ValidateAll(out message)
        };
    }

    private bool ValidateAll(out string message)
    {
        if (!ValidateStep1(out message))
            return false;

        if (!ValidateStep2(out message))
            return false;

        if (!ValidateStep3(out message))
            return false;

        return ValidateStep4(out message);
    }

    private bool ValidateStep1(out string message)
    {
        if (string.IsNullOrWhiteSpace(DisplayName))
        {
            message = "请填写模板名称。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(TargetDescription))
        {
            message = "请填写模板目标（将映射为 Assessment.Description）。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Instructions))
        {
            message = "请填写作答指导（将映射为 Assessment.Instructions）。";
            return false;
        }

        message = string.Empty;
        return true;
    }

    private bool ValidateStep2(out string message)
    {
        if (PoleRows.Count == 0)
        {
            message = "请至少添加一个极点。";
            return false;
        }

        var poleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in PoleRows)
        {
            var poleId = Normalize(row.Id);
            var poleName = Normalize(row.Name);

            if (string.IsNullOrWhiteSpace(poleId))
            {
                message = "极点ID不能为空。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(poleName))
            {
                message = $"极点 {poleId} 的名称不能为空。";
                return false;
            }

            if (!poleIds.Add(poleId))
            {
                message = $"极点ID重复：{poleId}";
                return false;
            }
        }

        if (RuleRows.Count == 0)
        {
            message = "请至少添加一条维度规则。";
            return false;
        }

        var dimensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in RuleRows)
        {
            var dimension = Normalize(row.Dimension);
            var positive = Normalize(row.PositivePoleId);
            var negative = Normalize(row.NegativePoleId);

            if (string.IsNullOrWhiteSpace(dimension))
            {
                message = "维度码不能为空。";
                return false;
            }

            if (!dimensions.Add(dimension))
            {
                message = $"维度码重复：{dimension}";
                return false;
            }

            if (string.IsNullOrWhiteSpace(positive))
            {
                message = $"维度 {dimension} 缺少正极。";
                return false;
            }

            if (!poleIds.Contains(positive))
            {
                message = $"维度 {dimension} 的正极不存在：{positive}";
                return false;
            }

            if (row.Mode == RuleMode.Bipolar)
            {
                if (string.IsNullOrWhiteSpace(negative))
                {
                    message = $"维度 {dimension} 选择了对立极点模式，必须填写负极。";
                    return false;
                }

                if (!poleIds.Contains(negative))
                {
                    message = $"维度 {dimension} 的负极不存在：{negative}";
                    return false;
                }

                if (string.Equals(positive, negative, StringComparison.OrdinalIgnoreCase))
                {
                    message = $"维度 {dimension} 的正负极不能相同。";
                    return false;
                }
            }
        }

        message = string.Empty;
        return true;
    }

    private bool ValidateStep3(out string message)
    {
        if (string.IsNullOrWhiteSpace(PromptContent))
        {
            message = "请填写 Prompt 正文。";
            return false;
        }

        message = string.Empty;
        return true;
    }

    private bool ValidateStep4(out string message)
    {
        if (string.IsNullOrWhiteSpace(GeneratedAssessmentId))
        {
            message = "自动生成模板ID失败，请检查模板名称。";
            return false;
        }

        message = string.Empty;
        return true;
    }

    private IReadOnlyList<TemplatePoleDraft> BuildPoleDrafts()
    {
        return PoleRows
            .Select(row => new TemplatePoleDraft(
                Require(row.Id),
                Require(row.Name),
                Normalize(row.Description)))
            .ToArray();
    }

    private IReadOnlyList<TemplateRuleDraft> BuildRuleDrafts()
    {
        return RuleRows
            .Select(row => new TemplateRuleDraft(
                Require(row.Dimension),
                Require(row.PositivePoleId),
                row.Mode == RuleMode.Bipolar ? Normalize(row.NegativePoleId) : null))
            .ToArray();
    }

    private void AddPoleRow()
    {
        AddPoleRow(string.Empty, string.Empty, string.Empty);
    }

    private void AddPoleRow(string id, string name, string description)
    {
        var row = new EditablePoleItem
        {
            Id = id,
            Name = name,
            Description = description
        };

        _poleIdSnapshot[row] = Normalize(row.Id);
        row.Changed.Subscribe(_ => HandlePoleRowChanged(row));
        PoleRows.Add(row);
        RaiseStructureDerivedProperties();
    }

    private void RemovePoleRow(EditablePoleItem? item)
    {
        if (item is null)
            return;

        PoleRows.Remove(item);
        _poleIdSnapshot.Remove(item);
        RaiseStructureDerivedProperties();
    }

    private void ClearPoleRows()
    {
        PoleRows.Clear();
        _poleIdSnapshot.Clear();
        RaiseStructureDerivedProperties();
    }

    private void AddRuleRow()
    {
        AddRuleRow(string.Empty, string.Empty, RuleMode.Bipolar, string.Empty);
    }

    private void AddRuleRow(string dimension, string positivePoleId, RuleMode mode, string? negativePoleId)
    {
        var row = new EditableRuleItem
        {
            Dimension = dimension,
            PositivePoleId = positivePoleId,
            Mode = mode,
            NegativePoleId = negativePoleId
        };

        row.Changed.Subscribe(_ => RaiseStructureDerivedProperties());
        RuleRows.Add(row);
        RaiseStructureDerivedProperties();
    }

    private void RemoveRuleRow(EditableRuleItem? item)
    {
        if (item is null)
            return;

        RuleRows.Remove(item);
        RaiseStructureDerivedProperties();
    }

    private void ClearRuleRows()
    {
        RuleRows.Clear();
        RaiseStructureDerivedProperties();
    }

    private string BuildGeneratedAssessmentId()
    {
        var name = Normalize(DisplayName);
        if (string.IsNullOrWhiteSpace(name))
            return "USR_CUSTOM_V1";

        var slug = new string(name
            .Select(ch =>
            {
                if (char.IsLetterOrDigit(ch))
                    return char.ToUpperInvariant(ch);
                return ch is ' ' or '-' or '_' or '.' ? '_' : '\0';
            })
            .Where(ch => ch != '\0')
            .ToArray());

        if (string.IsNullOrWhiteSpace(slug))
            slug = "CUSTOM";

        while (slug.EndsWith('_'))
            slug = slug[..^1];

        if (string.IsNullOrWhiteSpace(slug))
            slug = "CUSTOM";

        return $"USR_{slug}_V1";
    }

    private IReadOnlyList<string> BuildPoleIdOptions()
    {
        return PoleRows
            .Select(row => Normalize(row.Id))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Cast<string>()
            .ToArray();
    }

    private void RaiseStepFlags()
    {
        this.RaisePropertyChanged(nameof(IsStep1));
        this.RaisePropertyChanged(nameof(IsStep2));
        this.RaisePropertyChanged(nameof(IsStep3));
        this.RaisePropertyChanged(nameof(IsStep4));
        this.RaisePropertyChanged(nameof(StepDisplayText));
        this.RaisePropertyChanged(nameof(ShowPreviousButton));
        this.RaisePropertyChanged(nameof(ShowNextButton));
        this.RaisePropertyChanged(nameof(ShowSubmitButton));
    }

    private void HandlePoleRowChanged(EditablePoleItem row)
    {
        if (_isSynchronizingStructure)
            return;

        _poleIdSnapshot.TryGetValue(row, out var previousPoleId);
        var currentPoleId = Normalize(row.Id);

        if (!string.Equals(previousPoleId, currentPoleId, StringComparison.OrdinalIgnoreCase))
        {
            RewriteRulePoleReferences(previousPoleId, currentPoleId);
            _poleIdSnapshot[row] = currentPoleId;
        }

        RaiseStructureDerivedProperties();
    }

    private void RewriteRulePoleReferences(string? fromPoleId, string? toPoleId)
    {
        if (string.IsNullOrWhiteSpace(fromPoleId))
            return;

        foreach (var rule in RuleRows)
        {
            if (string.Equals(Normalize(rule.PositivePoleId), fromPoleId, StringComparison.OrdinalIgnoreCase))
                rule.PositivePoleId = toPoleId ?? string.Empty;

            if (string.Equals(Normalize(rule.NegativePoleId), fromPoleId, StringComparison.OrdinalIgnoreCase))
                rule.NegativePoleId = toPoleId;
        }
    }

    private void NormalizeRuleReferences()
    {
        var validPoleIds = new HashSet<string>(BuildPoleIdOptions(), StringComparer.OrdinalIgnoreCase);

        foreach (var row in RuleRows)
        {
            var positivePoleId = Normalize(row.PositivePoleId);
            if (positivePoleId is null || !validPoleIds.Contains(positivePoleId))
            {
                row.PositivePoleId = string.Empty;
            }
            else if (!string.Equals(row.PositivePoleId, positivePoleId, StringComparison.Ordinal))
            {
                row.PositivePoleId = positivePoleId;
            }

            if (row.Mode == RuleMode.SinglePole)
            {
                row.NegativePoleId = null;
                continue;
            }

            var negativePoleId = Normalize(row.NegativePoleId);
            if (negativePoleId is null || !validPoleIds.Contains(negativePoleId))
            {
                row.NegativePoleId = null;
            }
            else if (!string.Equals(row.NegativePoleId, negativePoleId, StringComparison.Ordinal))
            {
                row.NegativePoleId = negativePoleId;
            }
        }
    }

    private void RaiseStructureDerivedProperties()
    {
        if (_isSynchronizingStructure)
            return;

        _isSynchronizingStructure = true;
        try
        {
            NormalizeRuleReferences();
            RefreshPoleIdOptions();
            _structureRevision++;
        }
        finally
        {
            _isSynchronizingStructure = false;
        }

        this.RaisePropertyChanged(nameof(StructureRevision));
        this.RaisePropertyChanged(nameof(StructureSummary));
    }

    private void RefreshPoleIdOptions()
    {
        var latestOptions = BuildPoleIdOptions();
        if (_poleIdOptionsBacking.Count == latestOptions.Count)
        {
            var same = true;
            for (var i = 0; i < latestOptions.Count; i++)
            {
                if (!string.Equals(_poleIdOptionsBacking[i], latestOptions[i], StringComparison.Ordinal))
                {
                    same = false;
                    break;
                }
            }

            if (same)
                return;
        }

        _poleIdOptionsBacking.Clear();
        foreach (var option in latestOptions)
            _poleIdOptionsBacking.Add(option);
    }

    private static string? Normalize(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string Require(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("字段值不能为空。", nameof(value));

        return value.Trim();
    }
}

/// <summary>
///     规则模式。
/// </summary>
public enum RuleMode
{
    Bipolar = 0,
    SinglePole = 1
}

/// <summary>
///     极点行编辑模型。
/// </summary>
public sealed class EditablePoleItem : ReactiveObject
{
    private string? _description;
    private string _id = string.Empty;
    private string _name = string.Empty;

    public string Id
    {
        get => _id;
        set => this.RaiseAndSetIfChanged(ref _id, value);
    }

    public string Name
    {
        get => _name;
        set => this.RaiseAndSetIfChanged(ref _name, value);
    }

    public string? Description
    {
        get => _description;
        set => this.RaiseAndSetIfChanged(ref _description, value);
    }
}

/// <summary>
///     规则行编辑模型。
/// </summary>
public sealed class EditableRuleItem : ReactiveObject
{
    private string _dimension = string.Empty;
    private RuleMode _mode = RuleMode.Bipolar;
    private string? _negativePoleId;
    private string _positivePoleId = string.Empty;

    public string Dimension
    {
        get => _dimension;
        set => this.RaiseAndSetIfChanged(ref _dimension, value);
    }

    public string PositivePoleId
    {
        get => _positivePoleId;
        set => this.RaiseAndSetIfChanged(ref _positivePoleId, value);
    }

    public RuleMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
                return;

            this.RaiseAndSetIfChanged(ref _mode, value);
            this.RaisePropertyChanged(nameof(UsesNegativePole));
            this.RaisePropertyChanged(nameof(IsSinglePole));
            if (_mode == RuleMode.SinglePole)
                NegativePoleId = null;
        }
    }

    public bool IsSinglePole
    {
        get => Mode == RuleMode.SinglePole;
        set => Mode = value ? RuleMode.SinglePole : RuleMode.Bipolar;
    }

    public string? NegativePoleId
    {
        get => _negativePoleId;
        set => this.RaiseAndSetIfChanged(ref _negativePoleId, value);
    }

    public bool UsesNegativePole => Mode == RuleMode.Bipolar;
}
