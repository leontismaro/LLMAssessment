using System.Text;
using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.TemplateCatalog;

namespace LLMAssessment.App.Services;

/// <summary>
///     模板创建用例服务：将表单草稿映射为 Core 模型并持久化到模板目录。
/// </summary>
public sealed class TemplateAuthoringService : ITemplateAuthoringService
{
    private const string DefaultVersion = "1.0.0";
    private readonly IAssessmentCatalog _assessmentCatalog;

    public TemplateAuthoringService(IAssessmentCatalog assessmentCatalog)
    {
        _assessmentCatalog = assessmentCatalog ?? throw new ArgumentNullException(nameof(assessmentCatalog));
    }

    /// <inheritdoc />
    public async Task<TemplateCreationResult> CreateTemplateAsync(
        CreateTemplateDraft draft,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var displayName = RequireNonEmpty(draft.DisplayName, "模板名称");
        var assessmentId = ResolveAssessmentId(displayName);
        var targetDescription = RequireNonEmpty(draft.TargetDescription, "模板目标");
        var instructions = RequireNonEmpty(draft.Instructions, "作答指导");
        var promptContent = RequireNonEmpty(draft.PromptContent, "Prompt 正文");

        var poles = NormalizePoles(draft.Poles);
        var rules = NormalizeRules(draft.Rules, poles);

        var promptKey = ResolvePromptKey(assessmentId);
        var promptVersion = DefaultVersion;

        var assessment = new AssessmentDefinition(
            assessmentId,
            DefaultVersion,
            displayName,
            targetDescription,
            instructions,
            poles,
            rules,
            promptKey);

        var request = new CreateUserTemplateVersionRequest(
            ResolveOwnerUserId(),
            assessmentId,
            displayName,
            DefaultVersion,
            assessment,
            promptKey,
            promptVersion,
            promptContent,
            draft.IsPublished);

        var versionId = await _assessmentCatalog.CreateUserAssessmentVersionAsync(request, ct).ConfigureAwait(false);

        return new TemplateCreationResult(
            versionId,
            assessmentId,
            DefaultVersion,
            displayName,
            targetDescription,
            DateTimeOffset.UtcNow);
    }

    private static IReadOnlyList<Pole> NormalizePoles(IReadOnlyList<TemplatePoleDraft> poles)
    {
        ArgumentNullException.ThrowIfNull(poles);

        if (poles.Count == 0)
            throw new ArgumentException("至少需要一个极点定义。", nameof(poles));

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<Pole>(poles.Count);

        foreach (var pole in poles)
        {
            ArgumentNullException.ThrowIfNull(pole);

            var id = RequireNonEmpty(pole.Id, "极点ID");
            var name = RequireNonEmpty(pole.Name, "极点名称");
            var description = NormalizeText(pole.Description) ?? name;

            if (!ids.Add(id))
                throw new ArgumentException($"极点ID重复: {id}", nameof(poles));

            list.Add(new Pole(id, name, description));
        }

        return list;
    }

    private static IReadOnlyList<CalculationRule> NormalizeRules(
        IReadOnlyList<TemplateRuleDraft> rules,
        IReadOnlyList<Pole> poles)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (rules.Count == 0)
            throw new ArgumentException("至少需要一条维度规则。", nameof(rules));

        var poleIds = poles.Select(pole => pole.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dimensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<CalculationRule>(rules.Count);

        foreach (var rule in rules)
        {
            ArgumentNullException.ThrowIfNull(rule);

            var dimension = RequireNonEmpty(rule.Dimension, "维度码");
            var positiveId = RequireNonEmpty(rule.PositivePoleId, "正极ID");
            var negativeId = NormalizeText(rule.NegativePoleId);

            if (!dimensions.Add(dimension))
                throw new ArgumentException($"维度码重复: {dimension}", nameof(rules));

            if (!poleIds.Contains(positiveId))
                throw new ArgumentException($"规则引用了不存在的正极ID: {positiveId}", nameof(rules));

            if (!string.IsNullOrWhiteSpace(negativeId) && !poleIds.Contains(negativeId))
                throw new ArgumentException($"规则引用了不存在的负极ID: {negativeId}", nameof(rules));

            if (!string.IsNullOrWhiteSpace(negativeId) &&
                string.Equals(positiveId, negativeId, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"规则维度 {dimension} 的正负极不能相同。", nameof(rules));

            list.Add(new CalculationRule(dimension, positiveId, negativeId));
        }

        return list;
    }

    private static string ResolveOwnerUserId()
    {
        var candidate = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(candidate))
            return candidate.Trim();

        return "local-user";
    }

    private static string ResolveAssessmentId(string displayName)
    {
        var slug = Slugify(displayName);
        return $"USR_{slug}_V1";
    }

    private static string ResolvePromptKey(string assessmentId)
    {
        return $"{assessmentId}_PROMPT";
    }

    private static string RequireNonEmpty(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{fieldName}不能为空。");

        return value.Trim();
    }

    private static string? NormalizeText(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string Slugify(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Trim())
        {
            if (char.IsLetterOrDigit(c))
                builder.Append(char.ToUpperInvariant(c));
            else if (c is ' ' or '-' or '_' or '.')
                builder.Append('_');
        }

        if (builder.Length == 0)
            return "CUSTOM";

        while (builder.Length > 0 && builder[^1] == '_')
            builder.Length--;

        return builder.Length == 0 ? "CUSTOM" : builder.ToString();
    }
}
