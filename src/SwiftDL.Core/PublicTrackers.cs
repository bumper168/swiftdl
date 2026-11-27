namespace SwiftDL.Core;

/// <summary>
/// 公共 Tracker 列表：为种子补充 peer 来源，等效于常见 BT 客户端的「Tracker 加速」。
/// 全部是公开的第三方 Tracker，不需要自建服务器；失效的会由客户端自动忽略。
/// </summary>
internal static class PublicTrackers
{
    public static readonly IReadOnlyList<Uri> Defaults = new[]
    {
        "udp://tracker.opentrackr.org:1337/announce",
        "udp://open.stealth.si:80/announce",
        "udp://tracker.torrent.eu.org:451/announce",
        "udp://tracker.openbittorrent.com:6969/announce",
        "udp://exodus.desync.com:6969/announce",
        "udp://tracker.tiny-vps.com:6969/announce",
        "udp://explodie.org:6969/announce",
        "udp://tracker.dler.org:6969/announce",
        "udp://tracker.bittor.pw:1337/announce",
        "https://tracker.tamersunion.org:443/announce",
        "https://tracker.gbitt.info:443/announce"
    }.Select(url => new Uri(url)).ToArray();
}
