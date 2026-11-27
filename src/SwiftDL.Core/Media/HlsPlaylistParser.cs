using System.Globalization;

namespace SwiftDL.Core.Media;

/// <summary>
/// 手写的精简 HLS 播放列表解析器：支持主播放列表、媒体播放列表、
/// EXT-X-KEY（AES-128）、EXT-X-MAP、EXT-X-BYTERANGE 与 EXT-X-ENDLIST。
/// </summary>
public static class HlsPlaylistParser
{
    public static bool IsMasterPlaylist(string content) =>
        content.Contains("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase);

    public static HlsMasterPlaylist ParseMaster(string content, Uri baseUri)
    {
        var playlist = new HlsMasterPlaylist();
        Dictionary<string, string>? pending = null;

        foreach (var rawLine in ReadLines(content))
        {
            if (rawLine.StartsWith("#EXT-X-MEDIA:", StringComparison.OrdinalIgnoreCase))
            {
                var attributes = ParseAttributes(rawLine["#EXT-X-MEDIA:".Length..]);
                if (attributes.TryGetValue("TYPE", out var type) &&
                    type.Equals("AUDIO", StringComparison.OrdinalIgnoreCase) &&
                    attributes.TryGetValue("URI", out var audioUri) &&
                    !string.IsNullOrWhiteSpace(audioUri))
                {
                    playlist.HasSeparateAudio = true;
                }

                continue;
            }

            if (rawLine.StartsWith("#EXT-X-STREAM-INF:", StringComparison.OrdinalIgnoreCase))
            {
                pending = ParseAttributes(rawLine["#EXT-X-STREAM-INF:".Length..]);
                continue;
            }

            if (rawLine.StartsWith('#') || pending is null)
            {
                continue;
            }

            var uri = Resolve(baseUri, rawLine);
            if (uri is null)
            {
                pending = null;
                continue;
            }

            playlist.Variants.Add(new HlsVariant
            {
                Uri = uri,
                Bandwidth = ParseLong(pending, "BANDWIDTH") ?? 0,
                Resolution = pending.TryGetValue("RESOLUTION", out var resolution) ? resolution : null
            });
            pending = null;
        }

        return playlist;
    }

    public static HlsMediaPlaylist ParseMedia(string content, Uri baseUri)
    {
        var playlist = new HlsMediaPlaylist();
        HlsKeyInfo? key = null;
        double duration = 0;
        long? pendingLength = null;
        long? pendingOffset = null;
        long lastRangeEnd = 0;

        foreach (var rawLine in ReadLines(content))
        {
            if (rawLine.StartsWith("#EXT-X-MEDIA-SEQUENCE:", StringComparison.OrdinalIgnoreCase))
            {
                playlist.MediaSequence = ParseLong(rawLine["#EXT-X-MEDIA-SEQUENCE:".Length..]) ?? 0;
                continue;
            }

            if (rawLine.StartsWith("#EXT-X-ENDLIST", StringComparison.OrdinalIgnoreCase))
            {
                playlist.EndList = true;
                continue;
            }

            if (rawLine.StartsWith("#EXT-X-KEY:", StringComparison.OrdinalIgnoreCase))
            {
                key = ParseKey(rawLine["#EXT-X-KEY:".Length..], baseUri);
                continue;
            }

            if (rawLine.StartsWith("#EXT-X-MAP:", StringComparison.OrdinalIgnoreCase))
            {
                var attributes = ParseAttributes(rawLine["#EXT-X-MAP:".Length..]);
                if (attributes.TryGetValue("URI", out var mapUri))
                {
                    playlist.MapUri = Resolve(baseUri, mapUri);
                }

                continue;
            }

            if (rawLine.StartsWith("#EXT-X-BYTERANGE:", StringComparison.OrdinalIgnoreCase))
            {
                ParseByteRange(rawLine["#EXT-X-BYTERANGE:".Length..], out pendingLength, out pendingOffset);
                continue;
            }

            if (rawLine.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                var spec = rawLine["#EXTINF:".Length..];
                var comma = spec.IndexOf(',');
                var value = comma >= 0 ? spec[..comma] : spec;
                duration = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : 0;
                continue;
            }

            if (rawLine.StartsWith('#') || rawLine.Length == 0)
            {
                continue;
            }

            var uri = Resolve(baseUri, rawLine);
            if (uri is null)
            {
                continue;
            }

            var length = pendingLength;
            var offset = pendingOffset;
            if (length is > 0)
            {
                offset ??= lastRangeEnd;
                lastRangeEnd = offset.Value + length.Value;
            }
            else
            {
                offset = null;
                length = null;
            }

            playlist.Segments.Add(new HlsSegment
            {
                Uri = uri,
                Duration = duration,
                Sequence = playlist.MediaSequence + playlist.Segments.Count,
                Key = key,
                ByteLength = length,
                ByteOffset = offset
            });

            duration = 0;
            pendingLength = null;
            pendingOffset = null;
        }

        return playlist;
    }

    private static HlsKeyInfo? ParseKey(string attributesText, Uri baseUri)
    {
        var attributes = ParseAttributes(attributesText);
        var method = attributes.TryGetValue("METHOD", out var value) ? value : "NONE";

        if (method.Equals("NONE", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!method.Equals("AES-128", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"暂不支持 HLS 加密方式：{method}");
        }

        var uri = attributes.TryGetValue("URI", out var keyUri) ? Resolve(baseUri, keyUri) : null;
        if (uri is null)
        {
            throw new InvalidDataException("EXT-X-KEY 缺少有效的 URI");
        }

        return new HlsKeyInfo
        {
            Method = method,
            Uri = uri,
            Iv = attributes.TryGetValue("IV", out var iv) ? ParseHex(iv) : null
        };
    }

    private static void ParseByteRange(string text, out long? length, out long? offset)
    {
        length = null;
        offset = null;

        var at = text.IndexOf('@');
        var lengthText = at >= 0 ? text[..at] : text;
        if (long.TryParse(lengthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLength))
        {
            length = parsedLength;
        }

        if (at >= 0 &&
            long.TryParse(text[(at + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedOffset))
        {
            offset = parsedOffset;
        }
    }

    private static Dictionary<string, string> ParseAttributes(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;

        while (index < text.Length)
        {
            var equal = text.IndexOf('=', index);
            if (equal < 0)
            {
                break;
            }

            var name = text[index..equal].Trim();
            index = equal + 1;

            string value;
            if (index < text.Length && text[index] == '"')
            {
                var close = text.IndexOf('"', index + 1);
                if (close < 0)
                {
                    value = text[(index + 1)..];
                    index = text.Length;
                }
                else
                {
                    value = text[(index + 1)..close];
                    index = close + 1;
                }
            }
            else
            {
                var comma = text.IndexOf(',', index);
                if (comma < 0)
                {
                    value = text[index..].Trim();
                    index = text.Length;
                }
                else
                {
                    value = text[index..comma].Trim();
                    index = comma;
                }
            }

            if (name.Length > 0)
            {
                result[name] = value;
            }

            if (index < text.Length && text[index] == ',')
            {
                index++;
            }
        }

        return result;
    }

    private static byte[] ParseHex(string text)
    {
        var value = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        if (value.Length % 2 != 0)
        {
            value = "0" + value;
        }

        return Convert.FromHexString(value);
    }

    private static long? ParseLong(Dictionary<string, string> attributes, string name) =>
        attributes.TryGetValue(name, out var value) ? ParseLong(value) : null;

    private static long? ParseLong(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

    private static Uri? Resolve(Uri baseUri, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Uri.TryCreate(baseUri, value.Trim(), out var uri) ? uri : null;
    }

    private static IEnumerable<string> ReadLines(string content)
    {
        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.Trim('\r', ' ', '\t');
            if (trimmed.Length > 0)
            {
                yield return trimmed;
            }
        }
    }
}
