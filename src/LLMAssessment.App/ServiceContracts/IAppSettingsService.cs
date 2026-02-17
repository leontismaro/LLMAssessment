using LLMAssessment.Core.Models.Configuration;

namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     应用级设置服务：负责用户配置读写与运行时生效。
/// </summary>
public interface IAppSettingsService
{
    /// <summary>
    ///     读取当前系统 LLM 配置快照。
    /// </summary>
    SystemLlmOptions GetSystemLlmOptions();

    /// <summary>
    ///     保存系统 LLM 配置，并立即应用到运行时。
    /// </summary>
    Task SaveSystemLlmOptionsAsync(SystemLlmOptions options, CancellationToken ct = default);

    /// <summary>
    ///     读取当前主题偏好。
    /// </summary>
    AppThemePreference GetThemePreference();

    /// <summary>
    ///     保存主题偏好。
    /// </summary>
    Task SaveThemePreferenceAsync(AppThemePreference preference, CancellationToken ct = default);

    /// <summary>
    ///     读取应用介绍信息。
    /// </summary>
    AppAboutInfo GetAppAboutInfo();
}
