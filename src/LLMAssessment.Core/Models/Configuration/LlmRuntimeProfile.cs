namespace LLMAssessment.Core.Models.Configuration;

// ==========================================
// Layer 1: 系统级静态配置 (Source A)
// ==========================================

/// <summary>
///     系统级 LLM 默认配置。
///     映射 appsettings.json 中的 "LlmSettings" 节点或环境变量。
///     作用：当用户请求未指定参数时，提供系统兜底策略。
/// </summary>
public class SystemLlmOptions
{
    /// <summary>
    ///     配置节点名称
    /// </summary>
    public const string ConfigurationSection = "LlmSettings";

    /// <summary>
    ///     默认服务提供商 (例如: OpenAI, DeepSeek, Custom)
    /// </summary>
    public string DefaultProvider { get; set; } = "OpenAI";

    /// <summary>
    ///     全局默认模型 ID (例如: gpt-4o, deepseek-chat)
    /// </summary>
    public string DefaultModelId { get; set; } = "gpt-4o";

    /// <summary>
    ///     全局默认 API 密钥 (用于系统内部任务或兜底)
    /// </summary>
    public string? GlobalApiKey { get; set; }

    /// <summary>
    ///     全局默认端点 (如果不填，将使用 Provider 的官方默认地址)
    /// </summary>
    public string? GlobalEndpoint { get; set; }

    /// <summary>
    ///     是否启用 MVP 本地模式。
    ///     <para>true：题目与文本评分均使用本地实现，不调用真实 LLM。</para>
    ///     <para>false：使用真实 LLM 出题与评分。</para>
    /// </summary>
    public bool UseMvpRuntime { get; set; }
}

// ==========================================
// Layer 2: 用户请求级配置 (Source B)
// ==========================================

/// <summary>
///     用户传入的动态配置覆盖。
///     作用：允许用户在单次请求中携带自己的 Key 或指定模型，覆盖系统默认值。
/// </summary>
/// <param name="Provider">指定提供商 (可选)</param>
/// <param name="ApiKey">用户自己的 API Key (可选)</param>
/// <param name="ModelId">指定模型 ID (可选)</param>
/// <param name="Endpoint">自定义私有部署地址 (可选)</param>
public record UserLlmConfig(
    string? Provider = null,
    string? ApiKey = null,
    string? ModelId = null,
    string? Endpoint = null
);

// ==========================================
// Layer 3: 最终运行时画像 (Resolved Result)
// ==========================================

/// <summary>
///     最终用于构建 Kernel 的运行时配置画像。
///     这是一个只读记录，由 Factory 根据输入来源（系统托管或用户独占）解析产生。
/// </summary>
public record LlmRuntimeProfile
{
    /// <summary>
    ///     确定的服务提供商 (标准化后，如 "openai", "deepseek")
    /// </summary>
    public required string Provider { get; init; }

    /// <summary>
    ///     确定的 API 密钥 (必须存在，否则 Factory 应抛出异常)
    /// </summary>
    public required string ApiKey { get; init; }

    /// <summary>
    ///     确定的模型 ID
    /// </summary>
    public required string ModelId { get; init; }

    /// <summary>
    ///     确定的 API 端点。
    ///     <para>为 <see langword="null" /> 表示使用连接器默认官方地址。</para>
    /// </summary>
    public required Uri? Endpoint { get; init; }
}

// ==========================================
// Layer 0: 静态元数据 (Content)
// ==========================================

/// <summary>
///     知名 LLM 提供商的静态元数据。
///     避免在代码中到处散落硬编码的 URL。
/// </summary>
public static class LlmProviderMetadata
{
    /// <summary>
    ///     获取提供商的官方默认 API 地址。
    /// </summary>
    public static string GetDefaultEndpoint(string provider)
    {
        return provider.ToLowerInvariant() switch
        {
            "openai" => "https://api.openai.com/v1",
            "deepseek" => "https://api.deepseek.com", // DeepSeek 官方兼容端点
            "moonshot" => "https://api.moonshot.cn/v1", // Kimi
            _ => string.Empty // 自定义或未知提供商需显式提供 Endpoint
        };
    }
}
