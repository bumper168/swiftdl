using System.Text.Json;
using System.Text.Json.Serialization;

namespace SwiftDL.Core.Updates;

/// <summary>GitHub Release 里的一个下载文件。</summary>
public sealed record UpdateAsset(string Name, string Url, long Size);

/// <summary>解析出的版本信息。</summary>
public sealed record UpdateRelease(
    string Version,
    string Tag,
    string Title,
    string Notes,
    string PageUrl,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<UpdateAsset> Assets);

/// <summary>版本号比较（支持 1.2.3 / v1.2.3 / 1.2 这类写法）。</summary>
public static class VersionUtil
{
    public static int[] Parse(string? version)
    {
        var text = (version ?? string.Empty).Trim().TrimStart('v', 'V');
        var parts = text.Split('-', 2)[0].Split('.');
        var numbers = new int[Math.Max(parts.Length, 1)];
        for (var i = 0; i < parts.Length && i < numbers.Length; i++)
        {
            _ = int.TryParse(parts[i], out numbers[i]);
        }

        return numbers;
    }

    /// <summary>a 比 b 新返回正数，相同返回 0，更旧返回负数。</summary>
    public static int Compare(string? a, string? b)
    {
        var left = Parse(a);
        var right = Parse(b);
        var length = Math.Max(left.Length, right.Length);
        for (var i = 0; i < length; i++)
        {
            var l = i < left.Length ? left[i] : 0;
            var r = i < right.Length ? right[i] : 0;
            if (l != r)
            {
                return l - r;
            }
        }

        return 0;
    }
}

/// <summary>从 GitHub Releases 查询最新版本。只发一次 GET，不携带任何本机信息。</summary>
public sealed class UpdateChecker
{
    public const string Owner = "bumper168";
    public const string Repo = "swiftdl";

    public static string RepoUrl => $"https://github.com/{Owner}/{Repo}";

    private static readonly Uri LatestReleaseUri =
        new($"https://api.github.com/repos/{Owner}/{Repo}/releases/latest");

    /// <summary>API 被限流（403）时的兜底地址：网页版 release 页会重定向到具体 tag。</summary>
    private static readonly Uri LatestReleasePageUri =
        new($"https://github.com/{Owner}/{Repo}/releases/latest");

    private readonly HttpClient _http;
    private readonly string _userAgent;

    public UpdateChecker(HttpClient http, string currentVersion)
    {
        _http = http;
        _userAgent = $"SwiftDL/{currentVersion} (+{RepoUrl})";
    }

    /// <summary>返回比 currentVersion 更新的版本；没有更新或请求失败时返回 null。</summary>
    public async Task<UpdateRelease?> CheckAsync(
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseUri);
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                // 403 通常是共享出口 IP 用完了 GitHub 的匿名配额（60 次/小时），
                // 这时改抓网页版 release 页，页面不受 API 配额限制。
                return await CheckFromPageAsync(currentVersion, cancellationToken).ConfigureAwait(false);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var json = await JsonSerializer.DeserializeAsync<ReleaseDto>(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (json is null || string.IsNullOrWhiteSpace(json.TagName))
            {
                return null;
            }

            var version = json.TagName.Trim().TrimStart('v', 'V');
            if (VersionUtil.Compare(version, currentVersion) <= 0)
            {
                return null;
            }

            var assets = (json.Assets ?? [])
                .Where(asset => !string.IsNullOrWhiteSpace(asset.Name) && !string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
                .Select(asset => new UpdateAsset(asset.Name!, asset.BrowserDownloadUrl!, asset.Size))
                .ToList();

            return new UpdateRelease(
                version,
                json.TagName!,
                string.IsNullOrWhiteSpace(json.Name) ? $"v{version}" : json.Name!,
                json.Body ?? string.Empty,
                string.IsNullOrWhiteSpace(json.HtmlUrl) ? RepoUrl : json.HtmlUrl!,
                json.PublishedAt,
                assets);
        }
        catch (Exception)
        {
            try
            {
                return await CheckFromPageAsync(currentVersion, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>抓 releases/latest 网页，从重定向后的 URL 取 tag，再从资产链接取文件名。</summary>
    private async Task<UpdateRelease?> CheckFromPageAsync(string currentVersion, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(LatestReleasePageUri, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        // 重定向后的地址形如 https://github.com/bumper168/swiftdl/releases/tag/v0.6.1
        var tag = string.Empty;
        var finalUri = response.RequestMessage?.RequestUri;
        if (finalUri is not null)
        {
            var segments = finalUri.AbsolutePath.Trim('/').Split('/');
            var tagIndex = Array.FindIndex(segments, s => s.Equals("tag", StringComparison.OrdinalIgnoreCase));
            if (tagIndex >= 0 && tagIndex + 1 < segments.Length)
            {
                tag = Uri.UnescapeDataString(segments[tagIndex + 1]);
            }
        }

        if (tag.Length == 0)
        {
            return null;
        }

        var version = tag.TrimStart('v', 'V');
        if (VersionUtil.Compare(version, currentVersion) <= 0)
        {
            return null;
        }

        var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var assets = ParseAssetsFromHtml(html);

        if (assets.Count == 0)
        {
            // release 页的资产列表是异步加载的：静态页里只有一个 include 片段地址。
            // 形如 https://github.com/{owner}/{repo}/releases/expanded_assets/{tag}
            var expandedUri = new Uri(
                $"https://github.com/{Owner}/{Repo}/releases/expanded_assets/{Uri.EscapeDataString(tag)}");
            using var expanded = await _http.GetAsync(expandedUri, cancellationToken).ConfigureAwait(false);
            if (expanded.IsSuccessStatusCode)
            {
                var expandedHtml = await expanded.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                assets = ParseAssetsFromHtml(expandedHtml);
            }
        }

        if (assets.Count == 0)
        {
            return null;
        }

        return new UpdateRelease(
            version,
            tag,
            $"v{version}",
            string.Empty,
            finalUri!.AbsoluteUri,
            null,
            assets);
    }

    /// <summary>从 release 页 HTML 中抽取 /releases/download/&lt;tag&gt;/&lt;file&gt; 链接。</summary>
    public static IReadOnlyList<UpdateAsset> ParseAssetsFromHtml(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return [];
        }

        const string marker = "/releases/download/";
        var assets = new List<UpdateAsset>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = html.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            var start = index;
            // 链接可能是 /bumper168/swiftdl/releases/download/...，向前回退到属性引号处。
            while (start > 0 && html[start - 1] is not ('"' or '\'' or '<' or '>' or ' '))
            {
                start--;
            }

            var end = index;
            while (end < html.Length && html[end] is not ('"' or '\'' or '<' or '>' or ' ' or '\\'))
            {
                end++;
            }

            var path = html.Substring(start, end - start);
            var fileName = Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
            if (fileName.Length > 0 && seen.Add(path))
            {
                assets.Add(new UpdateAsset(fileName, "https://github.com" + path, 0));
            }

            index = html.IndexOf(marker, end, StringComparison.OrdinalIgnoreCase);
        }

        return assets;
    }

    /// <summary>优先取本平台的安装包，其次取本平台的 portable zip；别的系统、别的架构的包一律不碰。</summary>
    public static UpdateAsset? SelectAsset(UpdateRelease release)
    {
        var candidates = release.Assets.Where(asset => IsForCurrentPlatform(asset.Name)).ToList();

        return candidates.FirstOrDefault(asset =>
                   asset.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                   asset.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault(asset =>
                   asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 按文件名判断这份资产是不是给当前系统的：明确写了别的系统/别的架构就排除，
    /// 没写平台的老资产保留（否则老版本发布的历史包会被判成不可用）。
    /// </summary>
    private static bool IsForCurrentPlatform(string name)
    {
        var lower = name.ToLowerInvariant();

        // 签名文件不是安装包本体。
        if (lower.EndsWith(".sig", StringComparison.Ordinal))
        {
            return false;
        }

        var foreign = OperatingSystem.IsWindows()
            ? new[] { "macos", "osx", "darwin", "linux" }
            : OperatingSystem.IsMacOS()
                ? new[] { "windows", "win32", "win64", "win-", "linux" }
                : new[] { "windows", "win32", "win64", "win-", "macos", "osx", "darwin" };

        if (foreign.Any(token => lower.Contains(token, StringComparison.Ordinal)))
        {
            return false;
        }

        // 架构也要对得上：x64 客户端别拿 arm64 的包（反之亦然）。
        var isArm = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64;
        if (lower.Contains("arm64", StringComparison.Ordinal) || lower.Contains("aarch64", StringComparison.Ordinal))
        {
            return isArm;
        }

        if (lower.Contains("x64", StringComparison.Ordinal) || lower.Contains("x86_64", StringComparison.Ordinal))
        {
            return !isArm;
        }

        return true;
    }

    private sealed class ReleaseDto
    {
        [JsonPropertyName("tag_name")] public string? TagName { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("body")] public string? Body { get; set; }
        [JsonPropertyName("html_url")] public string? HtmlUrl { get; set; }
        [JsonPropertyName("published_at")] public DateTimeOffset? PublishedAt { get; set; }
        [JsonPropertyName("assets")] public AssetDto[]? Assets { get; set; }
    }

    private sealed class AssetDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; set; }
        [JsonPropertyName("size")] public long Size { get; set; }
    }
}
