using LLMAssessment.Core.Models;
using LLMAssessment.Core.Models.SessionRuntime;

namespace LLMAssessment.Core.Services;

/// <summary>
///     批次后处理器：对上游题目批次执行“ID 赋值 + 结构校验”等后处理逻辑。
/// </summary>
internal sealed class QuestionBatchPostProcessor
{
    private readonly QuestionIdAssigner _idAssigner;
    private readonly QuestionBatchValidator _validator;

    public QuestionBatchPostProcessor(string sessionId, AssessmentDefinition assessment)
    {
        _idAssigner = new QuestionIdAssigner(sessionId);
        _validator = new QuestionBatchValidator(assessment);
    }

    public List<Question> Process(ContextSnapshot snapshot, IReadOnlyList<Question> rawBatch)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(rawBatch);

        _idAssigner.Align(snapshot.IssuedQuestionSequence);
        var batch = _idAssigner.Assign(rawBatch);
        _validator.Validate(batch);
        return batch;
    }
}