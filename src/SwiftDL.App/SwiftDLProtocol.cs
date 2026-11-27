using Microsoft.Win32;

namespace SwiftDL.App;

/// <summary>
/// swiftdl:// 协议：注册到当前用户，用于浏览器在客户端未运行时唤起应用。
/// </summary>
internal static class SwiftDLProtocol
{
    private const string Scheme = "swiftdl";

    /// <summary>把当前 exe 注册为 swiftdl:// 的处理程序，路径变化后再次启动会更新。</summary>
    public static void Register()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Scheme}");
            if (key is null)
            {
                return;
            }

            key.SetValue(null, "URL:SwiftDL Protocol");
            key.SetValue("URL Protocol", string.Empty);

            using var command = key.CreateSubKey(@"shell\open\command");
            command?.SetValue(null, $"\"{exePath}\" \"%1\"");
        }
        catch (Exception)
        {
            // 注册失败只影响浏览器唤起，忽略。
        }
    }

    /// <summary>给资源管理器的 .torrent 文件加「用 SwiftDL 下载」右键项。</summary>
    public static void RegisterTorrentContextMenu()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(
                @"Software\Classes\SystemFileAssociations\.torrent\shell\SwiftDL");
            if (key is null)
            {
                return;
            }

            key.SetValue(null, "用 SwiftDL 下载");
            key.SetValue("Icon", $"\"{exePath}\",0");

            using var command = key.CreateSubKey("command");
            command?.SetValue(null, $"\"{exePath}\" --torrent \"%1\"");
        }
        catch (Exception)
        {
            // 注册失败只影响资源管理器右键，忽略。
        }
    }

    /// <summary>解析 swiftdl://download?url=...&amp;referer=... 形式的启动参数。</summary>
    public static ProtocolRequest? Parse(string[] args)
    {
        foreach (var arg in args)
        {
            if (!Uri.TryCreate(arg, UriKind.Absolute, out var uri) ||
                !uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var url = ExtractUrl(uri.Query);
            if (string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            var referer = GetQueryValue(uri.Query, "referer");
            return new ProtocolRequest(url, string.IsNullOrWhiteSpace(referer) ? null : referer);
        }

        return null;
    }

    /// <summary>
    /// 取出 url 参数：目标链接里经常带未转义的 &amp;（例如 ...?a=1&amp;b=2），
    /// 按 &amp; 切分会把它截成残链，所以这里手动截到 referer 参数之前。
    /// </summary>
    private static string? ExtractUrl(string query)
    {
        const string key = "url=";
        var start = query.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return null;
        }

        start += key.Length;
        var end = query.IndexOf("&referer=", start, StringComparison.OrdinalIgnoreCase);
        var raw = end < 0 ? query[start..] : query[start..end];

        // 注意不要做 '+' → 空格 的替换：链接里的 '+' 是合法字符，
        // 换成空格会直接让鉴权票据失效（百度 dlink 这类链接尤其明显）。
        return Uri.UnescapeDataString(raw.Trim());
    }

    private static string? GetQueryValue(string query, string key)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = pair.IndexOf('=');
            var name = index < 0 ? pair : pair[..index];
            if (!name.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = index < 0 ? string.Empty : pair[(index + 1)..];
            return Uri.UnescapeDataString(value);
        }

        return null;
    }
}

/// <summary>浏览器通过协议提交的下载请求。</summary>
internal sealed record ProtocolRequest(string Url, string? Referer);
