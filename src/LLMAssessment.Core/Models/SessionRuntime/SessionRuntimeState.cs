using LLMAssessment.Core.Models;

namespace LLMAssessment.Core.Models.SessionRuntime;

/// <summary>
///     会话运行态只读视图：用于上层展示当前题与答题进度。
/// </summary>
/// <param name="CurrentQuestion">当前待作答题目</param>
/// <param name="AnsweredCount">已提交答案数量</param>
public sealed record SessionRuntimeState(
    Question? CurrentQuestion,
    int AnsweredCount);
