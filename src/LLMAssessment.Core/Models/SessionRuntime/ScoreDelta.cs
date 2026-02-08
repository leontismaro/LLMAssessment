using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace LLMAssessment.Core.Models.SessionRuntime;

/// <summary>
///     计分增量（值对象）：本次答题对若干 scoreKey 的变化量。
/// </summary>
/// <param name="Deltas">分值增量字典</param>
internal sealed record ScoreDelta(IReadOnlyDictionary<string, double> Deltas)
{
    /// <summary>
    ///     空增量。
    /// </summary>
    public static ScoreDelta Empty { get; } = new(ImmutableDictionary<string, double>.Empty);

    /// <summary>
    ///     是否为空增量。
    /// </summary>
    public bool IsEmpty => Deltas.Count == 0;

    /// <summary>
    ///     从选择题答案计算计分增量。
    /// </summary>
    /// <param name="question">题目</param>
    /// <param name="answer">用户答案</param>
    public static ScoreDelta FromChoiceAnswer(Question question, UserAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(answer);

        if (answer.IsEmpty) return Empty;

        var deltas = new Dictionary<string, double>(StringComparer.Ordinal);

        for (var i = 0; i < answer.Values.Length; i++)
        {
            var optionId = answer.Values[i];
            var option = question.GetOption(optionId);
            if (option?.Scores is null || option.Scores.Count == 0) continue;

            foreach (var (key, value) in option.Scores)
                if (deltas.TryGetValue(key, out var current))
                    deltas[key] = current + value;
                else
                    deltas[key] = value;
        }

        return deltas.Count == 0
            ? Empty
            : new ScoreDelta(new ReadOnlyDictionary<string, double>(deltas));
    }
}