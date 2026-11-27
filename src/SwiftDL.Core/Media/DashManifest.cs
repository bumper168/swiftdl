using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SwiftDL.Core.Media;

/// <summary>DASH 清单中的一条轨道（video/audio）。</summary>
public sealed class DashTrack
{
    public required string ContentType { get; init; }

    public long Bandwidth { get; init; }

    /// <summary>初始化分片的绝对地址（init.mp4）。</summary>
    public string? InitUrl { get; set; }

    public List<string> SegmentUrls { get; } = [];
}

/// <summary>DASH 清单解析结果。</summary>
public sealed class DashManifest
{
    public bool IsLive { get; init; }

    public List<DashTrack> Tracks { get; } = [];
}

/// <summary>
/// 精简 DASH MPD 解析器：支持 BaseURL、SegmentTemplate（含 SegmentTimeline / duration）、
/// SegmentList 与单文件 Representation。动态清单（直播）与 DRM 暂不支持。
/// </summary>
public static class DashManifestParser
{
    private static readonly Regex NumberPattern = new(@"\$Number%0(\d+)d\$", RegexOptions.Compiled);
    private static readonly Regex IsoDurationPattern = new(
        @"^P(?:(\d+(?:\.\d+)?)D)?(?:T(?:(\d+(?:\.\d+)?)H)?(?:(\d+(?:\.\d+)?)M)?(?:(\d+(?:\.\d+)?)S)?)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static DashManifest Parse(string content, Uri manifestUri)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(content);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException("DASH 清单不是合法的 XML", ex);
        }

        var mpd = document.Root ?? throw new InvalidDataException("DASH 清单缺少根节点");
        var manifest = new DashManifest
        {
            IsLive = string.Equals(Attr(mpd, "type"), "dynamic", StringComparison.OrdinalIgnoreCase)
        };

        var totalSeconds = TryParseDuration(Attr(mpd, "mediaPresentationDuration"));
        var mpdBase = ResolveBase(manifestUri, FirstBaseUrl(mpd));

        foreach (var period in Children(mpd, "Period"))
        {
            var periodBase = ResolveBase(mpdBase, FirstBaseUrl(period));
            var periodSeconds = TryParseDuration(Attr(period, "duration")) ?? totalSeconds;

            foreach (var adaptation in Children(period, "AdaptationSet"))
            {
                var adaptationBase = ResolveBase(periodBase, FirstBaseUrl(adaptation));
                var adaptationContentType = NormalizeContentType(Attr(adaptation, "contentType"));

                foreach (var representation in Children(adaptation, "Representation"))
                {
                    var representationBase = ResolveBase(adaptationBase, FirstBaseUrl(representation));
                    var mime = Attr(representation, "mimeType") ?? Attr(adaptation, "mimeType");
                    var contentType = adaptationContentType
                        ?? NormalizeContentType(Attr(representation, "contentType"))
                        ?? ContentTypeFromMime(mime)
                        ?? "other";

                    var track = new DashTrack
                    {
                        ContentType = contentType,
                        Bandwidth = ParseLong(Attr(representation, "bandwidth")) ?? 0
                    };

                    var template = FindChild(representation, adaptation, period, "SegmentTemplate");
                    var segmentList = FindChild(representation, adaptation, period, "SegmentList");

                    if (template is not null)
                    {
                        BuildFromTemplate(track, template, representation, representationBase, periodSeconds);
                    }
                    else if (segmentList is not null)
                    {
                        BuildFromSegmentList(track, segmentList, representationBase);
                    }
                    else
                    {
                        track.SegmentUrls.Add(representationBase.ToString());
                    }

                    if (track.InitUrl is not null || track.SegmentUrls.Count > 0)
                    {
                        manifest.Tracks.Add(track);
                    }
                }
            }
        }

        if (manifest.Tracks.Count == 0)
        {
            throw new InvalidDataException("DASH 清单中没有可下载的 Representation");
        }

        return manifest;
    }

    private static void BuildFromTemplate(
        DashTrack track,
        XElement template,
        XElement representation,
        Uri representationBase,
        double? periodSeconds)
    {
        var media = Attr(template, "media");
        var initialization = Attr(template, "initialization");
        var timescale = Math.Max(1, ParseLong(Attr(template, "timescale")) ?? 1);
        var startNumber = ParseLong(Attr(template, "startNumber")) ?? 1;
        var duration = ParseLong(Attr(template, "duration"));
        var representationId = Attr(representation, "id");
        var bandwidth = ParseLong(Attr(representation, "bandwidth")) ?? 0;

        if (!string.IsNullOrWhiteSpace(initialization))
        {
            track.InitUrl = ResolveText(
                representationBase,
                Expand(initialization, representationId, bandwidth, startNumber, 0)).ToString();
        }

        if (string.IsNullOrWhiteSpace(media))
        {
            return;
        }

        var timeline = Child(template, "SegmentTimeline");
        if (timeline is not null)
        {
            long number = startNumber;
            long time = 0;
            var periodEnd = periodSeconds is > 0 ? (long)(periodSeconds.Value * timescale) : (long?)null;

            foreach (var entry in Children(timeline, "S"))
            {
                var explicitTime = ParseLong(Attr(entry, "t"));
                if (explicitTime.HasValue)
                {
                    time = explicitTime.Value;
                }

                var segmentDuration = ParseLong(Attr(entry, "d"))
                    ?? throw new InvalidDataException("SegmentTimeline 的 S 节点缺少 d 属性");
                var repeat = ParseLong(Attr(entry, "r")) ?? 0;
                if (repeat < 0)
                {
                    repeat = EstimateRepeats(time, segmentDuration, periodEnd);
                }

                for (var i = 0; i <= repeat; i++)
                {
                    track.SegmentUrls.Add(ResolveText(
                        representationBase,
                        Expand(media, representationId, bandwidth, number, time)).ToString());
                    number++;
                    time += segmentDuration;
                }
            }

            return;
        }

        if (duration is > 0)
        {
            if (periodSeconds is not > 0)
            {
                throw new InvalidDataException("DASH SegmentTemplate 缺少 mediaPresentationDuration，无法确定分片数量");
            }

            var count = (long)Math.Ceiling(periodSeconds.Value * timescale / duration.Value);
            var number = startNumber;
            for (long i = 0; i < count; i++)
            {
                track.SegmentUrls.Add(ResolveText(
                    representationBase,
                    Expand(media, representationId, bandwidth, number, 0)).ToString());
                number++;
            }

            return;
        }

        // 没有分片模板信息时，按单文件处理。
        track.SegmentUrls.Add(ResolveText(
            representationBase,
            Expand(media, representationId, bandwidth, startNumber, 0)).ToString());
    }

    private static void BuildFromSegmentList(DashTrack track, XElement segmentList, Uri representationBase)
    {
        var initialization = Child(segmentList, "Initialization");
        var initSource = initialization is null ? null : Attr(initialization, "sourceURL");
        if (!string.IsNullOrWhiteSpace(initSource))
        {
            track.InitUrl = ResolveText(representationBase, initSource).ToString();
        }

        foreach (var segment in Children(segmentList, "SegmentURL"))
        {
            var media = Attr(segment, "media");
            if (!string.IsNullOrWhiteSpace(media))
            {
                track.SegmentUrls.Add(ResolveText(representationBase, media).ToString());
            }
        }
    }

    private static string Expand(string template, string? representationId, long bandwidth, long number, long time)
    {
        var result = template.Replace("$RepresentationID$", representationId ?? string.Empty, StringComparison.Ordinal);
        result = result.Replace("$Bandwidth$", bandwidth.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        result = result.Replace("$Time$", time.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        result = NumberPattern.Replace(
            result,
            match => number.ToString(CultureInfo.InvariantCulture).PadLeft(int.Parse(match.Groups[1].Value), '0'));
        result = result.Replace("$Number$", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return result;
    }

    private static long EstimateRepeats(long time, long duration, long? periodEnd)
    {
        if (periodEnd is null || duration <= 0 || periodEnd <= time)
        {
            return 0;
        }

        var segments = (periodEnd.Value - time + duration - 1) / duration;
        return Math.Max(0, segments - 1);
    }

    private static string? NormalizeContentType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim().ToLowerInvariant();
        return normalized is "video" or "audio" or "text" or "image" ? normalized : null;
    }

    private static string? ContentTypeFromMime(string? mimeType)
    {
        if (string.IsNullOrWhiteSpace(mimeType))
        {
            return null;
        }

        if (mimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
        {
            return "video";
        }

        if (mimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
        {
            return "audio";
        }

        return null;
    }

    private static double? TryParseDuration(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var match = IsoDurationPattern.Match(value.Trim());
        if (!match.Success)
        {
            return null;
        }

        double Part(int index) => match.Groups[index].Success
            ? double.Parse(match.Groups[index].Value, CultureInfo.InvariantCulture)
            : 0;

        return Part(1) * 86400 + Part(2) * 3600 + Part(3) * 60 + Part(4);
    }

    private static IEnumerable<XElement> Children(XElement parent, string localName) =>
        parent.Elements().Where(element => element.Name.LocalName == localName);

    private static XElement? Child(XElement parent, string localName) =>
        Children(parent, localName).FirstOrDefault();

    private static XElement? FindChild(XElement self, XElement parent, XElement grandparent, string localName) =>
        Child(self, localName) ?? Child(parent, localName) ?? Child(grandparent, localName);

    private static string? FirstBaseUrl(XElement element) => Child(element, "BaseURL")?.Value.Trim();

    private static string? Attr(XElement element, string name) =>
        element.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == name)?.Value;

    private static long? ParseLong(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

    private static Uri ResolveBase(Uri baseUri, string? value) =>
        string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(baseUri, value.Trim(), out var uri) ? baseUri : uri;

    private static Uri ResolveText(Uri baseUri, string value) =>
        Uri.TryCreate(baseUri, value, out var uri) ? uri : new Uri(baseUri, Uri.EscapeDataString(value));
}
