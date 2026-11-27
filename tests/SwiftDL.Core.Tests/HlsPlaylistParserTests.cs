using SwiftDL.Core.Media;

namespace SwiftDL.Core.Tests;

public sealed class HlsPlaylistParserTests
{
    private static readonly Uri BaseUri = new("https://cdn.example.com/video/master.m3u8");

    [Fact]
    public void MasterPlaylist_ReadsVariantsAndResolvesRelativeUris()
    {
        var playlist = HlsPlaylistParser.ParseMaster(
            """
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=640x360
            low/index.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=2400000,RESOLUTION=1280x720
            https://other.example.com/high.m3u8
            """,
            BaseUri);

        Assert.Equal(2, playlist.Variants.Count);
        Assert.Equal("https://cdn.example.com/video/low/index.m3u8", playlist.Variants[0].Uri.ToString());
        Assert.Equal(800000L, playlist.Variants[0].Bandwidth);
        Assert.Equal("640x360", playlist.Variants[0].Resolution);
        Assert.Equal("https://other.example.com/high.m3u8", playlist.Variants[1].Uri.ToString());
    }

    [Fact]
    public void MasterPlaylist_DetectsSeparateAudioTrack()
    {
        var playlist = HlsPlaylistParser.ParseMaster(
            """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aud",NAME="main",URI="audio/index.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=2400000,AUDIO="aud"
            video/index.m3u8
            """,
            BaseUri);

        Assert.True(playlist.HasSeparateAudio);
        Assert.Single(playlist.Variants);
    }

    [Fact]
    public void MasterPlaylist_WithoutAudioMedia_DoesNotFlagSeparateAudio()
    {
        var playlist = HlsPlaylistParser.ParseMaster(
            """
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=800000
            video/index.m3u8
            """,
            BaseUri);

        Assert.False(playlist.HasSeparateAudio);
    }

    [Fact]
    public void MediaPlaylist_ParsesSegmentsKeyMapAndByteRange()
    {
        var playlist = HlsPlaylistParser.ParseMedia(
            """
            #EXTM3U
            #EXT-X-VERSION:7
            #EXT-X-TARGETDURATION:4
            #EXT-X-MEDIA-SEQUENCE:10
            #EXT-X-MAP:URI="init.mp4"
            #EXT-X-KEY:METHOD=AES-128,URI="key.bin",IV=0x000102030405060708090A0B0C0D0E0F
            #EXT-X-BYTERANGE:1000@0
            #EXTINF:2.0,
            seg.ts
            #EXT-X-BYTERANGE:500
            #EXTINF:2.0,
            seg.ts
            #EXT-X-ENDLIST
            """,
            BaseUri);

        Assert.True(playlist.EndList);
        Assert.Equal(10L, playlist.MediaSequence);
        Assert.Equal("https://cdn.example.com/video/init.mp4", playlist.MapUri!.ToString());
        Assert.Equal(2, playlist.Segments.Count);

        var first = playlist.Segments[0];
        Assert.Equal(10L, first.Sequence);
        Assert.Equal(2.0, first.Duration);
        Assert.Equal(1000L, first.ByteLength);
        Assert.Equal(0L, first.ByteOffset);
        Assert.Equal("AES-128", first.Key!.Method);
        Assert.Equal("https://cdn.example.com/video/key.bin", first.Key.Uri!.ToString());
        Assert.Equal(16, first.Key.Iv!.Length);
        Assert.Equal(0x0F, first.Key.Iv[15]);

        // 第二个分片没有显式 offset，应紧接着上一个 byte range。
        Assert.Equal(500L, playlist.Segments[1].ByteLength);
        Assert.Equal(1000L, playlist.Segments[1].ByteOffset);
    }

    [Fact]
    public void MediaPlaylist_WithUnknownEncryption_Throws()
    {
        Assert.Throws<NotSupportedException>(() => HlsPlaylistParser.ParseMedia(
            """
            #EXTM3U
            #EXT-X-KEY:METHOD=SAMPLE-AES,URI="key.bin"
            #EXTINF:2.0,
            seg.ts
            #EXT-X-ENDLIST
            """,
            BaseUri));
    }
}
