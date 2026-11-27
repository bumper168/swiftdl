namespace SwiftDL.Core.Media;

/// <summary>根据 URL 或响应类型判断媒体形态。</summary>
public enum MediaKind
{
    /// <summary>普通文件，走分段 Range 下载。</summary>
    Progressive,

    /// <summary>HLS（m3u8 播放列表）。</summary>
    Hls,

    /// <summary>DASH（mpd 清单）。</summary>
    Dash
}

/// <summary>媒体类型识别：优先看 URL 后缀，其次看探测到的 Content-Type。</summary>
public static class MediaDetector
{
    public static MediaKind FromUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return MediaKind.Progressive;
        }

        var path = uri.AbsolutePath;
        if (path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
        {
            return MediaKind.Hls;
        }

        if (path.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase))
        {
            return MediaKind.Dash;
        }

        return MediaKind.Progressive;
    }

    public static MediaKind FromContentType(string? mediaType)
    {
        if (string.IsNullOrWhiteSpace(mediaType))
        {
            return MediaKind.Progressive;
        }

        var value = mediaType.Trim();
        if (value.Contains("mpegurl", StringComparison.OrdinalIgnoreCase))
        {
            return MediaKind.Hls;
        }

        if (value.Contains("dash+xml", StringComparison.OrdinalIgnoreCase))
        {
            return MediaKind.Dash;
        }

        return MediaKind.Progressive;
    }
}
