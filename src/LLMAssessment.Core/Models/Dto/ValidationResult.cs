using System.Collections.Immutable;

namespace LLMAssessment.Core.Models.Dto;

/// <summary>
///     验证结果封装，支持多错误收集。
///     设计为不可变结构体，避免堆分配开销。
/// </summary>
public readonly struct ValidationResult
{
    private readonly ImmutableArray<string> _errors;

    /// <summary>
    ///     验证是否通过。
    /// </summary>
    public bool IsValid => _errors.IsDefaultOrEmpty;

    /// <summary>
    ///     错误消息集合（验证通过时为空数组）。
    /// </summary>
    public IReadOnlyList<string> Errors => _errors.IsDefault
        ? Array.Empty<string>()
        : _errors;

    /// <summary>
    ///     首个错误消息（便捷访问，兼容单错误场景）。
    /// </summary>
    public string? FirstError => _errors.IsDefaultOrEmpty ? null : _errors[0];

    private ValidationResult(ImmutableArray<string> errors)
    {
        _errors = errors;
    }

    /// <summary>
    ///     创建成功结果
    /// </summary>
    public static ValidationResult Success()
    {
        return default;
    }

    /// <summary>
    ///     创建单错误失败结果。
    /// </summary>
    public static ValidationResult Fail(string error)
    {
        return new ValidationResult([error]);
    }

    /// <summary>
    ///     创建多错误失败结果。
    /// </summary>
    public static ValidationResult Fail(IEnumerable<string> errors)
    {
        return new ValidationResult([..errors]);
    }

    /// <summary>
    ///     合并多个验证结果（用于批量验证场景）。
    /// </summary>
    public static ValidationResult Merge(params ValidationResult[] results)
    {
        var allErrors = results
            .Where(r => !r.IsValid)
            .SelectMany(r => r.Errors)
            .ToImmutableArray();

        return allErrors.IsEmpty ? Success() : new ValidationResult(allErrors);
    }

    /// <summary>
    ///     隐式转换为布尔值，便于 if 判断。
    /// </summary>
    public static implicit operator bool(ValidationResult result)
    {
        return result.IsValid;
    }
}