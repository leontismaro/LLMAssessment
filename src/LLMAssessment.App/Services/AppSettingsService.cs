using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using LLMAssessment.App.ServiceContracts;
using LLMAssessment.Core.Models.Configuration;
using Microsoft.Extensions.Options;

namespace LLMAssessment.App.Services;

/// <summary>
///     用户设置持久化服务：写入本地配置文件，并同步到运行时对象。
/// </summary>
public sealed class AppSettingsService : IAppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly SemaphoreSlim _fileGate = new(1, 1);
    private readonly string _settingsFilePath;
    private readonly object _stateLock = new();
    private readonly SystemLlmOptions _systemLlmOptions;
    private UserSettingsDocument _document;

    public AppSettingsService(IOptions<SystemLlmOptions> systemLlmOptions)
    {
        ArgumentNullException.ThrowIfNull(systemLlmOptions);

        _systemLlmOptions = systemLlmOptions.Value;
        _settingsFilePath = ResolveSettingsFilePath();
        _document = LoadDocument();
        ApplyToRuntime(_document.SystemLlm, _systemLlmOptions);
    }

    /// <inheritdoc />
    public SystemLlmOptions GetSystemLlmOptions()
    {
        lock (_stateLock)
        {
            return Clone(_systemLlmOptions);
        }
    }

    /// <inheritdoc />
    public async Task SaveSystemLlmOptionsAsync(SystemLlmOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        UserSettingsDocument snapshot;

        lock (_stateLock)
        {
            var normalized = Normalize(options);
            ApplyToRuntime(normalized, _systemLlmOptions);
            _document = _document with
            {
                SystemLlm = normalized
            };
            snapshot = _document;
        }

        await SaveDocumentAsync(snapshot, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public AppThemePreference GetThemePreference()
    {
        lock (_stateLock)
        {
            return _document.ThemePreference;
        }
    }

    /// <inheritdoc />
    public async Task SaveThemePreferenceAsync(AppThemePreference preference, CancellationToken ct = default)
    {
        UserSettingsDocument snapshot;

        lock (_stateLock)
        {
            _document = _document with
            {
                ThemePreference = preference
            };
            snapshot = _document;
        }

        await SaveDocumentAsync(snapshot, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public AppAboutInfo GetAppAboutInfo()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(AppSettingsService).Assembly;
        var assemblyName = assembly.GetName().Name ?? "LLMAssessment";
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        var version = string.IsNullOrWhiteSpace(informationalVersion)
            ? assembly.GetName().Version?.ToString() ?? "0.0.0"
            : informationalVersion;
        var author = assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
        if (string.IsNullOrWhiteSpace(author))
            author = "LLMAssessment Contributors";

        // 仓库地址先给默认值，后续可迁移到配置项或程序集元数据。
        return new AppAboutInfo(
            assemblyName,
            version,
            author,
            "MIT",
            "git@github.com:leontismaro/LLMAssessment.git");
    }

    private static string ResolveSettingsFilePath()
    {
        var basePath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(basePath))
            basePath = AppContext.BaseDirectory;

        return Path.Combine(basePath, "LLMAssessment", "config", "user-settings.json");
    }

    private UserSettingsDocument LoadDocument()
    {
        var directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        if (!File.Exists(_settingsFilePath))
        {
            return new UserSettingsDocument(
                Normalize(_systemLlmOptions),
                AppThemePreference.FollowSystem);
        }

        try
        {
            var raw = File.ReadAllText(_settingsFilePath);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return new UserSettingsDocument(
                    Normalize(_systemLlmOptions),
                    AppThemePreference.FollowSystem);
            }

            var dto = JsonSerializer.Deserialize<UserSettingsDto>(raw, JsonOptions);
            if (dto is null)
            {
                return new UserSettingsDocument(
                    Normalize(_systemLlmOptions),
                    AppThemePreference.FollowSystem);
            }

            var themePreference = ParseThemePreference(dto.ThemePreference);
            var systemLlm = dto.SystemLlm is null
                ? Normalize(_systemLlmOptions)
                : Normalize(dto.SystemLlm);
            return new UserSettingsDocument(systemLlm, themePreference);
        }
        catch
        {
            // 配置文件损坏时降级为当前运行时默认值，避免启动失败。
            return new UserSettingsDocument(
                Normalize(_systemLlmOptions),
                AppThemePreference.FollowSystem);
        }
    }

    private async Task SaveDocumentAsync(UserSettingsDocument document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);

        var directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var dto = new UserSettingsDto
        {
            SystemLlm = Clone(document.SystemLlm),
            ThemePreference = document.ThemePreference.ToString()
        };

        var json = JsonSerializer.Serialize(dto, JsonOptions);

        await _fileGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await File.WriteAllTextAsync(_settingsFilePath, json, ct).ConfigureAwait(false);
        }
        finally
        {
            _fileGate.Release();
        }
    }

    private static AppThemePreference ParseThemePreference(string? value)
    {
        if (Enum.TryParse<AppThemePreference>(value, true, out var preference))
            return preference;
        return AppThemePreference.FollowSystem;
    }

    private static void ApplyToRuntime(SystemLlmOptions source, SystemLlmOptions target)
    {
        target.DefaultProvider = source.DefaultProvider;
        target.DefaultModelId = source.DefaultModelId;
        target.GlobalApiKey = source.GlobalApiKey;
        target.GlobalEndpoint = source.GlobalEndpoint;
        target.UseMvpRuntime = source.UseMvpRuntime;
    }

    private static SystemLlmOptions Normalize(SystemLlmOptions source)
    {
        return new SystemLlmOptions
        {
            DefaultProvider = string.IsNullOrWhiteSpace(source.DefaultProvider) ? "openai" : source.DefaultProvider.Trim(),
            DefaultModelId = string.IsNullOrWhiteSpace(source.DefaultModelId) ? "gpt-4o" : source.DefaultModelId.Trim(),
            GlobalApiKey = string.IsNullOrWhiteSpace(source.GlobalApiKey) ? null : source.GlobalApiKey.Trim(),
            GlobalEndpoint = string.IsNullOrWhiteSpace(source.GlobalEndpoint) ? null : source.GlobalEndpoint.Trim(),
            UseMvpRuntime = source.UseMvpRuntime
        };
    }

    private static SystemLlmOptions Clone(SystemLlmOptions source)
    {
        return new SystemLlmOptions
        {
            DefaultProvider = source.DefaultProvider,
            DefaultModelId = source.DefaultModelId,
            GlobalApiKey = source.GlobalApiKey,
            GlobalEndpoint = source.GlobalEndpoint,
            UseMvpRuntime = source.UseMvpRuntime
        };
    }

    private sealed record UserSettingsDocument(
        SystemLlmOptions SystemLlm,
        AppThemePreference ThemePreference);

    private sealed class UserSettingsDto
    {
        [JsonPropertyName("system_llm")]
        public SystemLlmOptions? SystemLlm { get; init; }

        [JsonPropertyName("theme_preference")]
        public string? ThemePreference { get; init; }
    }
}
