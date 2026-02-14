using LLMAssessment.Core.Models;

namespace LLMAssessment.Core.Services;

/// <summary>
///     题目批次校验器：用于对 LLM 生成的题目进行结构与计分约束校验。
/// </summary>
internal sealed class QuestionBatchValidator
{
    private readonly HashSet<string>? _allowedScoreKeys;

    public QuestionBatchValidator(AssessmentDefinition assessment)
    {
        ArgumentNullException.ThrowIfNull(assessment);

        if (assessment.Poles.Count == 0)
            return;

        _allowedScoreKeys = assessment.Poles
            .Select(pole => pole.Id)
            .ToHashSet(StringComparer.Ordinal);
    }

    public void Validate(IReadOnlyList<Question> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);

        if (_allowedScoreKeys is null)
            return;

        foreach (var question in batch)
        {
            if (!question.IsChoiceType)
                continue;

            if (question.Options.Length == 0)
                throw new FormatException($"选择题缺少 options：QuestionId={question.Id}");

            var hasAnyScore = false;

            foreach (var option in question.Options)
            {
                if (option.Scores is null)
                    throw new FormatException($"选择题选项缺少 scores：QuestionId={question.Id} OptionId={option.Id}");

                if (option.Scores.Count > 0)
                    hasAnyScore = true;

                foreach (var scoreKey in option.Scores.Keys)
                    if (!_allowedScoreKeys.Contains(scoreKey))
                        throw new FormatException(
                            $"选择题选项包含未知 scoreKey：QuestionId={question.Id} OptionId={option.Id} scoreKey={scoreKey}");
            }

            if (!hasAnyScore)
                throw new FormatException($"选择题未提供任何计分项：QuestionId={question.Id}");
        }
    }
}