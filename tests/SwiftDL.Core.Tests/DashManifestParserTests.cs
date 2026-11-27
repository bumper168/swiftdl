using SwiftDL.Core.Media;

namespace SwiftDL.Core.Tests;

public sealed class DashManifestParserTests
{
    private static readonly Uri ManifestUri = new("https://cdn.example.com/movie/manifest.mpd");

    [Fact]
    public void SegmentTemplateWithDuration_BuildsNumberedUrls()
    {
        var manifest = DashManifestParser.Parse(
            """
            <MPD type="static" mediaPresentationDuration="PT6S">
              <Period>
                <AdaptationSet mimeType="video/mp4">
                  <BaseURL>video/</BaseURL>
                  <SegmentTemplate media="seg-$Number%05d$.m4s"
                                   initialization="init.mp4"
                                   timescale="1" duration="2" startNumber="1"/>
                  <Representation id="v1" bandwidth="1500000"/>
                </AdaptationSet>
              </Period>
            </MPD>
            """,
            ManifestUri);

        var track = Assert.Single(manifest.Tracks);
        Assert.False(manifest.IsLive);
        Assert.Equal("video", track.ContentType);
        Assert.Equal("https://cdn.example.com/movie/video/init.mp4", track.InitUrl);
        Assert.Equal(
            new[]
            {
                "https://cdn.example.com/movie/video/seg-00001.m4s",
                "https://cdn.example.com/movie/video/seg-00002.m4s",
                "https://cdn.example.com/movie/video/seg-00003.m4s"
            },
            track.SegmentUrls);
    }

    [Fact]
    public void SegmentTimeline_ExpandsRepeatAndTimePlaceholder()
    {
        var manifest = DashManifestParser.Parse(
            """
            <MPD type="static" mediaPresentationDuration="PT5S">
              <Period>
                <AdaptationSet contentType="audio" mimeType="audio/mp4">
                  <SegmentTemplate media="$RepresentationID$/$Time$.m4s"
                                   initialization="$RepresentationID$/init.mp4"
                                   timescale="1000">
                    <SegmentTimeline>
                      <S t="0" d="2000" r="1"/>
                      <S d="1000"/>
                    </SegmentTimeline>
                  </SegmentTemplate>
                  <Representation id="a1" bandwidth="128000"/>
                </AdaptationSet>
              </Period>
            </MPD>
            """,
            ManifestUri);

        var track = Assert.Single(manifest.Tracks);
        Assert.Equal("audio", track.ContentType);
        Assert.Equal("https://cdn.example.com/movie/a1/init.mp4", track.InitUrl);
        Assert.Equal(
            new[]
            {
                "https://cdn.example.com/movie/a1/0.m4s",
                "https://cdn.example.com/movie/a1/2000.m4s",
                "https://cdn.example.com/movie/a1/4000.m4s"
            },
            track.SegmentUrls);
    }

    [Fact]
    public void SegmentList_BuildsUrlsWithInitialization()
    {
        var manifest = DashManifestParser.Parse(
            """
            <MPD type="static" mediaPresentationDuration="PT4S">
              <Period>
                <AdaptationSet mimeType="audio/mp4">
                  <Representation id="a1" bandwidth="96000">
                    <SegmentList>
                      <Initialization sourceURL="audio-init.mp4"/>
                      <SegmentURL media="audio-1.m4s"/>
                      <SegmentURL media="audio-2.m4s"/>
                    </SegmentList>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """,
            ManifestUri);

        var track = Assert.Single(manifest.Tracks);
        Assert.Equal("https://cdn.example.com/movie/audio-init.mp4", track.InitUrl);
        Assert.Equal(
            new[]
            {
                "https://cdn.example.com/movie/audio-1.m4s",
                "https://cdn.example.com/movie/audio-2.m4s"
            },
            track.SegmentUrls);
    }

    [Fact]
    public void DynamicManifest_IsMarkedAsLive()
    {
        var manifest = DashManifestParser.Parse(
            """
            <MPD type="dynamic">
              <Period>
                <AdaptationSet mimeType="video/mp4">
                  <Representation id="v1" bandwidth="800000">
                    <BaseURL>video.mp4</BaseURL>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """,
            ManifestUri);

        Assert.True(manifest.IsLive);
        Assert.Single(manifest.Tracks);
    }
}
