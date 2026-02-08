using LLMAssessment.Core.Models.Configuration;
using Microsoft.SemanticKernel;

namespace LLMAssessment.Core.Abstractions;

/// <summary>
///     LLM Kernel 生产工厂接口。
///     负责根据上下文（用户输入或系统预设）组装可执行的 Semantic Kernel 实例。
/// </summary>
public interface ILlmKernelFactory
{
    /// <summary>
    ///     创建一个全新的 Kernel 实例。
    /// </summary>
    /// <param name="userConfig">
    ///     用户自定义配置（可选）。
    ///     <para>如果提供此参数，将完全忽略系统预设，仅使用用户提供的凭证连接。</para>
    ///     <para>如果为 null，则回退使用系统配置 (appsettings/ENV)。</para>
    /// </param>
    /// <returns>配置完毕的 Kernel 实例 (Transient)</returns>
    /// <exception cref="InvalidOperationException">当必要的配置（如 Key 或 Model）缺失时抛出。</exception>
    Kernel CreateKernel(UserLlmConfig? userConfig = null);
}