using System.Security.Cryptography;

namespace SwiftDL.Core.Updates;

/// <summary>
/// 更新包的可信校验。
///
/// 规则：发布时用本机的 ECDSA P-256 私钥对安装包/压缩包的 SHA-256 摘要签名，
/// 签名文件和包一起上传到 Release（<c>包名.sig</c>，base64 一行）。
/// 客户端只内嵌公钥，验不过就不装。
///
/// 这样即使 GitHub 账号被盗、Release 被替换成别的 exe，攻击者没有私钥也签不出能通过的包。
/// 私钥放在发布机的 <c>.keys/</c>，绝不进仓库。
/// </summary>
public static class UpdateTrust
{
    /// <summary>发布签名公钥（P-256，SPKI PEM）。换钥匙要同时改发布脚本。</summary>
    public const string PublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEdOGeJBLUKDarVP25MH1ZtzgacwXF
        L7ySbuP7gn6u2lfJYGE5aYbaSklSBdq5621V44Heg7gWnbLE8m0qoBMF2g==
        -----END PUBLIC KEY-----
        """;

    /// <summary>允许下载更新包的域名：GitHub 本体和它的发布资源 CDN。</summary>
    private static readonly string[] TrustedHosts =
    [
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com",
        "codeload.github.com"
    ];

    /// <summary>算文件的 SHA-256 摘要（流式，大文件不占内存）。</summary>
    public static byte[] HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }

    /// <summary>用内嵌公钥验证「摘要 + 签名」。</summary>
    public static bool VerifyDigest(byte[] digest, string? signatureBase64)
    {
        if (digest.Length != 32 || string.IsNullOrWhiteSpace(signatureBase64))
        {
            return false;
        }

        try
        {
            var signature = Convert.FromBase64String(signatureBase64.Trim());
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(PublicKeyPem);
            return ecdsa.VerifyHash(digest, signature);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>下载地址是否可信：必须 https，且主机在白名单内。</summary>
    public static bool IsTrustedUrl(string? url, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            reason = "地址无效";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            reason = $"不是 https：{uri.Scheme}";
            return false;
        }

        if (!TrustedHosts.Any(host => uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase)))
        {
            reason = $"域名不在白名单：{uri.Host}";
            return false;
        }

        return true;
    }

    /// <summary>
    /// 把 Release 里的文件名变成安全的本地文件名：去掉目录部分和非法字符，
    /// 防止 <c>..\..\</c> 这类名字把文件写到别处。
    /// </summary>
    public static string SafeFileName(string? name)
    {
        var leaf = Path.GetFileName((name ?? string.Empty).Replace('\\', '/'));
        foreach (var bad in Path.GetInvalidFileNameChars())
        {
            leaf = leaf.Replace(bad, '_');
        }

        return string.IsNullOrWhiteSpace(leaf) || leaf is "." or ".."
            ? "update.bin"
            : leaf;
    }
}