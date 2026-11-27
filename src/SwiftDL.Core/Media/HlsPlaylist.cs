namespace SwiftDL.Core.Media;

/// <summary>HLS 主播放列表中的一个码率变体。</summary>
public sealed class HlsVariant
{
    public required Uri Uri { get; init; }

    public long Bandwidth { get; init; }

    public string? Resolution { get; init; }
}

/// <summary>HLS 主播放列表（EXT-X-STREAM-INF）。</summary>
public sealed class HlsMasterPlaylist
{
    public List<HlsVariant> Variants { get; } = [];

    /// <summary>是否存在独立的音频轨道（EXT-X-MEDIA:TYPE=AUDIO），需要额外合并。</summary>
    public bool HasSeparateAudio { get; set; }
}

/// <summary>HLS 加密信息（目前支持 AES-128）。</summary>
public sealed class HlsKeyInfo
{
    public required string Method { get; init; }

    public Uri? Uri { get; init; }

    public byte[]? Iv { get; init; }
}

/// <summary>HLS 媒体播放列表中的一个分片。</summary>
public sealed class HlsSegment
{
    public required Uri Uri { get; init; }

    public double Duration { get; init; }

    public long Sequence { get; init; }

    public HlsKeyInfo? Key { get; init; }

    public long? ByteLength { get; init; }

    public long? ByteOffset { get; init; }
}

/// <summary>HLS 媒体播放列表。</summary>
public sealed class HlsMediaPlaylist
{
    public List<HlsSegment> Segments { get; } = [];

    /// <summary>fMP4 分片的初始化段（EXT-X-MAP）。</summary>
    public Uri? MapUri { get; set; }

    /// <summary>是否包含 EXT-X-ENDLIST；直播流为 false。</summary>
    public bool EndList { get; set; }

    public long MediaSequence { get; set; }
}
