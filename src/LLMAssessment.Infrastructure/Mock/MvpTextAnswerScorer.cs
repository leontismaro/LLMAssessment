using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models.Dto;
using LLMAssessment.Core.Models.SessionRuntime;

namespace LLMAssessment.Infrastructure.Mock;

/// <summary>
///     MVP 文本评分器：使用本地确定性规则生成评分结果，不依赖外部 LLM。
/// </summary>
public sealed class MvpTextAnswerScorer : ITextAnswerScorer
{
    /// <inheritdoc />
    public Task<IReadOnlyList<TextScoringResult>> ScoreBatchAsync(
        ContextSnapshot snapshot,
        IReadOnlyList<TextScoringWorkItem> workItems,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(workItems);

        if (workItems.Count == 0)
            return Task.FromResult<IReadOnlyList<TextScoringResult>>(Array.Empty<TextScoringResult>());

        var poleIds = snapshot.Plan.TemplateDefinition.Poles
            .Select(pole => pole.Id?.Trim())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var results = new List<TextScoringResult>(workItems.Count);

        foreach (var workItem in workItems)
        {
            ct.ThrowIfCancellationRequested();

            if (poleIds.Length == 0)
            {
                results.Add(TextScoringResult.Failure(workItem.AnswerRecordId, "模板未定义可用极点，无法评分。"));
                continue;
            }

            var answerText = BuildAnswerText(workItem.Answer);
            if (string.IsNullOrWhiteSpace(answerText))
            {
                results.Add(TextScoringResult.Failure(workItem.AnswerRecordId, "文本答案为空，无法评分。"));
                continue;
            }

            var primaryIndex = ComputeStableHash($"{workItem.Question.Id}|{answerText}") % poleIds.Length;
            var primaryPole = poleIds[primaryIndex];

            var delta = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                [primaryPole!] = 1d
            };

            if (poleIds.Length > 1)
            {
                var secondaryPole = poleIds[(primaryIndex + 1) % poleIds.Length];
                if (!string.Equals(secondaryPole, primaryPole, StringComparison.Ordinal))
                    delta[secondaryPole!] = 0.25d;
            }

            results.Add(TextScoringResult.Success(
                workItem.AnswerRecordId,
                delta,
                $"[MVP] 本地规则评分：主极点 {primaryPole}。"));
        }

        return Task.FromResult<IReadOnlyList<TextScoringResult>>(results);
    }

    private static string BuildAnswerText(Core.Models.UserAnswer answer)
    {
        if (answer.IsEmpty)
            return string.Empty;

        return string.Join(" ", answer.GetMultipleValues().Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()));
    }

    private static int ComputeStableHash(string value)
    {
        const uint fnvOffset = 2166136261;
        const uint fnvPrime = 16777619;

        unchecked
        {
            var hash = fnvOffset;
            foreach (var ch in value)
            {
                hash ^= ch;
                hash *= fnvPrime;
            }

            return (int)(hash & 0x7FFFFFFF);
        }
    }
}
