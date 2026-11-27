namespace SwiftDL.Core;

/// <summary>
/// 只转发浏览器实际发送的少量必要请求头，并丢弃非法内容，避免请求头注入。
/// </summary>
public static class RequestHeaderPolicy
{
    /// <summary>
    /// 默认请求 UA。部分下载站按浏览器 UA 做防盗链校验，非浏览器 UA 会直接返回 403。
    /// </summary>
    public const string DefaultUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";

    private static readonly HashSet<string> AllowedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cookie",
        "Referer",
        "Origin",
        "User-Agent",
        "Authorization",
        "Accept",
        "Accept-Language"
    };

    public static Dictionary<string, string> Sanitize(IReadOnlyDictionary<string, string>? headers)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (headers is null)
        {
            return result;
        }

        foreach (var (name, value) in headers)
        {
            if (!AllowedNames.Contains(name) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            // 阻止头注入，并限制单值长度。
            if (value.Contains('\r') || value.Contains('\n') || value.Length > 8192)
            {
                continue;
            }

            result[name] = value;
        }

        return result;
    }
}
