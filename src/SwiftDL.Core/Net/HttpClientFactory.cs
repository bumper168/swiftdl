using System.Net;

namespace SwiftDL.Core.Net;

/// <summary>统一的 HttpClient 构造：应用设置里的代理优先，留空跟随系统。</summary>
public static class HttpClientFactory
{
    public static HttpClient Create(string? proxyUrl, TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(20)
        };

        var url = (proxyUrl ?? string.Empty).Trim();
        if (url.Length > 0)
        {
            handler.Proxy = new WebProxy(url);
            handler.UseProxy = true;
        }

        return new HttpClient(handler) { Timeout = timeout };
    }
}
