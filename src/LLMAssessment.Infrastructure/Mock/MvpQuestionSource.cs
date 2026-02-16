using System.Collections.Immutable;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.Enums;
using LLMAssessment.Core.Models.SessionRuntime;

namespace LLMAssessment.Infrastructure.Mock;

/// <summary>
///     MVP 题源：返回固定规则生成的题目，用于 UI 联调。
/// </summary>
public sealed class MvpQuestionSource : IQuestionSource
{
    /// <inheritdoc />
    public Task<List<Question>> FetchBatchAsync(
        int batchSize,
        ContextSnapshot snapshot,
        bool usePlugin,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentNullException.ThrowIfNull(snapshot);

        var result = new List<Question>(batchSize);
        var startSequence = Math.Max(snapshot.IssuedQuestionSequence, snapshot.AnsweredQuestions.Count);

        for (var i = 0; i < batchSize; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var sequence = startSequence + i + 1;
            result.Add(BuildQuestion(sequence));
        }

        return Task.FromResult(result);
    }

    private static Question BuildQuestion(int sequence)
    {
        var remainder = sequence % 4;

        return remainder switch
        {
            1 => BuildSingleChoice(sequence),
            2 => BuildMultipleChoice(sequence),
            3 => BuildOpenEnded(sequence),
            _ => BuildFillInTheBlank(sequence)
        };
    }

    private static Question BuildSingleChoice(int sequence)
    {
        return new Question
        {
            Id = $"Q{sequence:000}",
            Text = $"[MVP] 你在新环境里更偏向哪种反应？（第 {sequence} 题）",
            Type = QuestionType.SingleChoice,
            IsOptional = true,
            Options =
            [
                new QuestionOption("A", "先行动再调整", new Dictionary<string, double> { ["E"] = 1 }.ToImmutableDictionary(StringComparer.Ordinal)),
                new QuestionOption("B", "先观察再行动", new Dictionary<string, double> { ["I"] = 1 }.ToImmutableDictionary(StringComparer.Ordinal)),
                new QuestionOption("C", "与人讨论后行动", new Dictionary<string, double> { ["E"] = 0.5, ["I"] = 0.5 }.ToImmutableDictionary(StringComparer.Ordinal))
            ]
        };
    }

    private static Question BuildMultipleChoice(int sequence)
    {
        return new Question
        {
            Id = $"Q{sequence:000}",
            Text = $"[MVP] 以下哪些描述符合你当前状态？（可多选，第 {sequence} 题）",
            Type = QuestionType.MultipleChoice,
            IsOptional = true,
            MinSelections = 1,
            MaxSelections = 3,
            Options =
            [
                new QuestionOption("A", "更关注细节", new Dictionary<string, double> { ["S"] = 1 }.ToImmutableDictionary(StringComparer.Ordinal)),
                new QuestionOption("B", "更关注趋势", new Dictionary<string, double> { ["N"] = 1 }.ToImmutableDictionary(StringComparer.Ordinal)),
                new QuestionOption("C", "更关注逻辑", new Dictionary<string, double> { ["T"] = 1 }.ToImmutableDictionary(StringComparer.Ordinal)),
                new QuestionOption("D", "更关注感受", new Dictionary<string, double> { ["F"] = 1 }.ToImmutableDictionary(StringComparer.Ordinal))
            ]
        };
    }

    private static Question BuildOpenEnded(int sequence)
    {
        return new Question
        {
            Id = $"Q{sequence:000}",
            Text = $"[MVP] 用一句话描述你今天最想解决的问题。（第 {sequence} 题）",
            Type = QuestionType.OpenEnded,
            IsOptional = true,
            MaxLength = 120,
            Placeholder = "请输入一句话"
        };
    }

    private static Question BuildFillInTheBlank(int sequence)
    {
        return new Question
        {
            Id = $"Q{sequence:000}",
            Text = $"[MVP] 请补全：我希望在 ____ 周内完成 ____。（第 {sequence} 题）",
            Type = QuestionType.FillInTheBlank,
            IsOptional = true,
            ExpectedSlotCount = 2,
            MaxLength = 40,
            Placeholder = "请填写"
        };
    }
}
