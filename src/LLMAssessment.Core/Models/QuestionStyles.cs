namespace LLMAssessment.Core.Models;

/// <summary>
///     题目风格常量。作为传递给 LLM 的提示字符串。
/// </summary>
public static class QuestionStyles
{
    /// <summary>直接问答："你通常喜欢独处吗？"</summary>
    public const string Direct = "direct";

    /// <summary>场景式："在周末派对上，你会..."</summary>
    public const string Scenario = "scenario";

    /// <summary>抽象比喻："你更像是一座孤岛还是一片大陆？"</summary>
    public const string Abstract = "abstract";

    /// <summary>反问："什么让你感觉到..."</summary>
    public const string Socratic = "socratic";
}