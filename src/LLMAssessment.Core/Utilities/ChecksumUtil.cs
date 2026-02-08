using System.Security.Cryptography;
using System.Text;

namespace LLMAssessment.Core.Utilities;

/// <summary>
///     校验摘要工具：统一文本规范化与 SHA-256 计算。
/// </summary>
public static class ChecksumUtil
{
    /// <summary>
    ///     计算文本的 SHA-256（十六进制小写）。
    /// </summary>
    /// <param name="content">原始文本</param>
    public static string ComputeSha256Hex(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var normalized = NormalizeText(content);
        var bytes = Encoding.UTF8.GetBytes(normalized);
        return ComputeSha256Hex(bytes);
    }

    /// <summary>
    ///     计算字节数组的 SHA-256（十六进制小写）。
    /// </summary>
    /// <param name="content">原始字节</param>
    public static string ComputeSha256Hex(ReadOnlySpan<byte> content)
    {
        Span<byte> hashBuffer = stackalloc byte[32];
        SHA256.HashData(content, hashBuffer);
        return Convert.ToHexString(hashBuffer).ToLowerInvariant();
    }

    /// <summary>
    ///     统一换行符并裁剪首尾空白，减少跨平台差异。
    /// </summary>
    /// <param name="content">原始文本</param>
    public static string NormalizeText(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        return content
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
    }
}