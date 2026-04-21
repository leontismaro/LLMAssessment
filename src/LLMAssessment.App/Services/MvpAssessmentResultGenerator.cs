using LLMAssessment.Core.Models.SessionPersistence;
using LLMAssessment.Core.Models.SessionResults;

namespace LLMAssessment.App.Services;

/// <summary>
///     MVP 结果生成器：基于会话快照做本地规则聚合。
/// </summary>
public sealed class MvpAssessmentResultGenerator
{
    private const int ResultSchemaVersion = 2;
    private const string ResultSource = "mvp_simulated";

    public SessionAssessmentResult Generate(SessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var definition = snapshot.Plan.TemplateDefinition;
        var poleNames = definition.Poles
            .GroupBy(pole => pole.Id, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group =>
                {
                    var sample = group.First();
                    return string.IsNullOrWhiteSpace(sample.Name) ? sample.Id : sample.Name;
                },
                StringComparer.Ordinal);

        var poleScores = BuildPoleScores(snapshot);
        var dimensions = BuildDimensions(definition.Rules, poleScores);
        var profileCode = BuildProfileCode(dimensions);

        var answeredCount = snapshot.Answers.Count;
        var targetQuestionCount = Math.Max(snapshot.Plan.Config.QuestionCount, 0);
        var completionRate = targetQuestionCount <= 0
            ? 0
            : Math.Min(1d, answeredCount / (double)targetQuestionCount);

        var title = string.IsNullOrWhiteSpace(profileCode)
            ? definition.Title
            : $"{definition.Title} · {profileCode}";

        var summary = BuildSummary(profileCode, answeredCount, targetQuestionCount);
        var sections = BuildSections(
            definition.Title,
            profileCode,
            dimensions,
            poleScores,
            poleNames,
            answeredCount,
            targetQuestionCount,
            completionRate);
        var rawText = BuildRawText(title, summary, sections);

        return new SessionAssessmentResult(
            ResultSchemaVersion,
            snapshot.SessionId,
            definition.Id,
            ResultSource,
            title,
            summary,
            sections,
            rawText,
            DateTimeOffset.UtcNow);
    }

    private static Dictionary<string, double> BuildPoleScores(SessionSnapshot snapshot)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var pole in snapshot.Plan.TemplateDefinition.Poles)
            result[pole.Id] = 0;

        foreach (var answer in snapshot.Answers)
        {
            if (answer.ScoreDelta is null || answer.ScoreDelta.Count == 0)
                continue;

            foreach (var (key, value) in answer.ScoreDelta)
            {
                if (string.IsNullOrWhiteSpace(key))
                    continue;

                result.TryGetValue(key, out var existing);
                result[key] = existing + value;
            }
        }

        return result;
    }

    private static List<DimensionAggregate> BuildDimensions(
        IReadOnlyList<Core.Models.CalculationRule> rules,
        IReadOnlyDictionary<string, double> poleScores)
    {
        var result = new List<DimensionAggregate>(rules.Count);
        foreach (var rule in rules)
        {
            poleScores.TryGetValue(rule.PositiveId, out var positiveScore);
            var hasNegative = !string.IsNullOrWhiteSpace(rule.NegativeId);
            var negativeId = hasNegative ? rule.NegativeId : null;
            var negativeScore = 0d;
            if (hasNegative && negativeId is not null)
                poleScores.TryGetValue(negativeId, out negativeScore);

            var netScore = positiveScore - negativeScore;
            var dominantPoleId = !hasNegative || netScore >= 0
                ? rule.PositiveId
                : negativeId!;

            result.Add(new DimensionAggregate(
                rule.Dimension,
                netScore,
                dominantPoleId));
        }

        return result;
    }

    private static string BuildProfileCode(IReadOnlyList<DimensionAggregate> dimensions)
    {
        if (dimensions.Count == 0)
            return string.Empty;

        return string.Concat(dimensions.Select(item => item.DominantPoleId))
            .Trim();
    }

    private static string BuildSummary(string profileCode, int answeredCount, int targetQuestionCount)
    {
        if (string.IsNullOrWhiteSpace(profileCode))
            return $"已基于 {answeredCount}/{targetQuestionCount} 题完成本地规则聚合。";

        return $"基于 {answeredCount}/{targetQuestionCount} 题作答，当前倾向类型为 {profileCode}（MVP 本地规则生成）。";
    }

    private static IReadOnlyList<ResultSection> BuildSections(
        string templateTitle,
        string profileCode,
        IReadOnlyList<DimensionAggregate> dimensions,
        IReadOnlyDictionary<string, double> poleScores,
        IReadOnlyDictionary<string, string> poleNames,
        int answeredCount,
        int targetQuestionCount,
        double completionRate)
    {
        var sections = new List<ResultSection>();
        sections.Add(new ResultSection(
            "profile",
            "结果画像",
            ResultSectionTypes.Markdown,
            BuildProfileNarrative(templateTitle, profileCode, answeredCount, targetQuestionCount, completionRate),
            null,
            null,
            null));

        var dimensionScores = dimensions
            .OrderByDescending(item => Math.Abs(item.NetScore))
            .ThenBy(item => item.Dimension, StringComparer.Ordinal)
            .Select(item => new ResultScoreItem(
                $"{item.Dimension} · {ResolvePoleLabel(item.DominantPoleId, poleNames)}",
                item.NetScore))
            .ToArray();
        if (dimensionScores.Length > 0)
        {
            sections.Add(new ResultSection(
                "dimension_scores",
                "维度分解",
                ResultSectionTypes.ScoreList,
                null,
                null,
                null,
                dimensionScores));
        }

        var insights = BuildInsights(profileCode, poleScores, poleNames, answeredCount, targetQuestionCount, completionRate);
        if (insights.Count > 0)
        {
            sections.Add(new ResultSection(
                "insights",
                "关键信号",
                ResultSectionTypes.KeyValue,
                null,
                null,
                insights,
                null));
        }

        var actions = BuildActionItems(poleScores, poleNames);
        sections.Add(new ResultSection(
            "actions",
            "下一步建议",
            ResultSectionTypes.BulletList,
            null,
            actions,
            null,
            null));

        return sections;
    }

    private static string BuildProfileNarrative(
        string templateTitle,
        string profileCode,
        int answeredCount,
        int targetQuestionCount,
        double completionRate)
    {
        var profileText = string.IsNullOrWhiteSpace(profileCode)
            ? "当前暂无稳定的倾向编码。"
            : $"当前倾向编码为 {profileCode}。";

        return $"{templateTitle} 的本次测评已完成 {answeredCount}/{targetQuestionCount} 题（完成率 {completionRate:P0}）。{profileText}";
    }

    private static List<ResultKeyValueItem> BuildInsights(
        string profileCode,
        IReadOnlyDictionary<string, double> poleScores,
        IReadOnlyDictionary<string, string> poleNames,
        int answeredCount,
        int targetQuestionCount,
        double completionRate)
    {
        var pairs = new List<ResultKeyValueItem>
        {
            new("样本完成", $"{answeredCount}/{targetQuestionCount}"),
            new("完成率", completionRate.ToString("P0"))
        };

        if (!string.IsNullOrWhiteSpace(profileCode))
            pairs.Add(new("倾向编码", profileCode));

        var sortedPoles = poleScores
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .ToArray();
        if (sortedPoles.Length == 0)
            return pairs;

        var strongest = sortedPoles[0];
        var weakest = sortedPoles[^1];
        pairs.Add(new("最高极点", $"{ResolvePoleLabel(strongest.Key, poleNames)} ({strongest.Value:F2})"));
        pairs.Add(new("最低极点", $"{ResolvePoleLabel(weakest.Key, poleNames)} ({weakest.Value:F2})"));

        return pairs;
    }

    private static IReadOnlyList<string> BuildActionItems(
        IReadOnlyDictionary<string, double> poleScores,
        IReadOnlyDictionary<string, string> poleNames)
    {
        var sorted = poleScores
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .ToArray();

        if (sorted.Length == 0)
        {
            return
            [
                "当前样本量较少，建议继续完成更多题目后再查看结果。",
                "请结合近期真实行为观察，不要仅凭一次测评下结论。",
                "后续可使用同一模板复测，对比变化趋势。"
            ];
        }

        var strongest = ResolvePoleLabel(sorted[0].Key, poleNames);
        var secondary = ResolvePoleLabel(sorted[Math.Min(1, sorted.Length - 1)].Key, poleNames);
        var weakest = ResolvePoleLabel(sorted[^1].Key, poleNames);

        return
        [
            $"优先在近期任务中发挥「{strongest}」相关优势，形成稳定正反馈。",
            $"当遇到选择冲突时，关注「{secondary}」与「{weakest}」的平衡，避免单一偏好过载。",
            "结果仅反映当前样本，建议阶段性复测并结合真实反馈修正判断。"
        ];
    }

    private static string ResolvePoleLabel(string poleId, IReadOnlyDictionary<string, string> poleNames)
    {
        return poleNames.TryGetValue(poleId, out var name)
            ? $"{name}({poleId})"
            : poleId;
    }

    private static string BuildRawText(
        string title,
        string summary,
        IReadOnlyList<ResultSection> sections)
    {
        var lines = new List<string> { title, summary };

        foreach (var section in sections)
        {
            if (!string.IsNullOrWhiteSpace(section.Title))
                lines.Add($"[{section.Title}]");

            if (section.HasText && section.Text is not null)
                lines.Add(section.Text);

            if (section.HasItems && section.Items is not null)
                lines.AddRange(section.Items.Select(item => $"- {item}"));

            if (section.HasPairs && section.Pairs is not null)
                lines.AddRange(section.Pairs.Select(item => $"{item.Key}: {item.Value}"));

            if (section.HasScores && section.Scores is not null)
                lines.AddRange(section.Scores.Select(item => $"{item.Label}: {item.Value:F2}"));
        }

        return string.Join(Environment.NewLine, lines.Where(line => !string.IsNullOrWhiteSpace(line)));
    }

    private sealed record DimensionAggregate(
        string Dimension,
        double NetScore,
        string DominantPoleId);
}
