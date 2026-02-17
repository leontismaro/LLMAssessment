using System.Net;
using LLMAssessment.Core.Abstractions;
using LLMAssessment.Core.Models.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;

namespace LLMAssessment.Infrastructure.Llm;

/// <summary>
///     高性能 LLM 工厂实现。
///     <para>特性 1：单用户本地应用复用共享 HttpClient。</para>
///     <para>特性 2：支持“用户独占模式”与“系统托管模式”的自动切换。</para>
/// </summary>
public sealed class LlmKernelFactory : ILlmKernelFactory
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<LlmKernelFactory> _logger;
    private readonly SystemLlmOptions _systemOptions;

    public LlmKernelFactory(
        IOptions<SystemLlmOptions> systemOptions,
        ILogger<LlmKernelFactory> logger)
    {
        // 捕获当前的系统配置快照
        _systemOptions = systemOptions.Value;
        _logger = logger;
        _httpClient = CreateHttpClient();
    }

    public Kernel CreateKernel(UserLlmConfig? userConfig = null)
    {
        // 1. 策略选择：决定配置来源 (User OR System)
        var profile = ResolveRuntimeProfile(userConfig);

        // 2. 验证：快速失败 (Fail Fast)
        ValidateProfile(profile);

        // 3. 构建 Kernel
        var builder = Kernel.CreateBuilder();

        // 注入日志依赖
        builder.Services.AddSingleton(_logger);

        // 根据标准化后的 Provider 配置连接
        // 目前主要支持 OpenAI 兼容协议 (OpenAI, DeepSeek, Kimi, LocalLLM 等)
        if (IsProfileOpenAiCompatible(profile))
        {
            if (profile.Endpoint is null)
                builder.AddOpenAIChatCompletion(
                    profile.ModelId,
                    profile.ApiKey,
                    httpClient: _httpClient);
            else
                builder.AddOpenAIChatCompletion(
                    profile.ModelId,
                    apiKey: profile.ApiKey,
                    httpClient: _httpClient,
                    endpoint: profile.Endpoint);
        }
        else
        {
            //TODO
            // 如果未来支持 AzureOpenAI 或其他特殊协议，在此扩展
            throw new NotSupportedException($"暂不支持非 OpenAI 兼容协议的 Provider: {profile.Provider}");
        }

        return builder.Build();
    }

    private static string NormalizeProvider(string? provider)
    {
        var value = (provider ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(value)) return "openai";

        return value switch
        {
            "kimi" => "moonshot",
            _ => value
        };
    }

    private static Uri? ParseEndpoint(string? endpoint)
    {
        return string.IsNullOrWhiteSpace(endpoint) ? null : new Uri(endpoint, UriKind.Absolute);
    }

    /// <summary>
    ///     核心逻辑：将输入源解析为统一的运行时画像。
    /// </summary>
    private LlmRuntimeProfile ResolveRuntimeProfile(UserLlmConfig? user)
    {
        // === 分支A  系统托管模式 ===

        if (user == null)
            return new LlmRuntimeProfile
            {
                Provider = NormalizeProvider(_systemOptions.DefaultProvider),
                ApiKey = (_systemOptions.GlobalApiKey ?? string.Empty).Trim(),
                ModelId = _systemOptions.DefaultModelId.Trim(),
                Endpoint = ParseEndpoint(_systemOptions.GlobalEndpoint)
            };

        return new LlmRuntimeProfile
        {
            Provider = NormalizeProvider(user.Provider),
            ApiKey = (user.ApiKey ?? string.Empty).Trim(),
            ModelId = (user.ModelId ?? string.Empty).Trim(),
            Endpoint = ParseEndpoint(user.Endpoint)
        };
    }

    /// <summary>
    ///     完整性校验。如果数据不合法，直接炸掉
    /// </summary>
    private static void ValidateProfile(LlmRuntimeProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.ApiKey))
            throw new InvalidOperationException(
                "无法创建 Kernel：缺少 API Key。请检查用户输入或系统配置。");

        if (string.IsNullOrWhiteSpace(profile.ModelId))
            throw new InvalidOperationException(
                "无法创建 Kernel：未指定模型 ID (ModelId)。");
    }

    /// <summary>
    ///     判断是否使用 OpenAI 兼容连接器。
    ///     包括：Official OpenAI, DeepSeek, Moonshot(Kimi), LocalAI 等。
    /// </summary>
    private static bool IsProfileOpenAiCompatible(LlmRuntimeProfile profile)
    {
        return profile.Provider is "openai" or "deepseek" or "custom" or "moonshot";
    }

    private HttpClient CreateHttpClient()
    {
        var handler = new LlmHttpLoggingHandler(_logger)
        {
            InnerHandler = new HttpClientHandler
            {
                // Python 指纹会声明 gzip/deflate，开启自动解压避免返回压缩字节导致 JSON 解析失败。
                AutomaticDecompression = DecompressionMethods.GZip |
                                         DecompressionMethods.Deflate |
                                         DecompressionMethods.Brotli
            }
        };

        var client = new HttpClient(handler, true)
        {
            DefaultRequestVersion = HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };

        return client;
    }
}
