using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace SwiftDL.App;

/// <summary>
/// 本地 API 的配对信息。配对码持久化在 %APPDATA%\SwiftDL\endpoint.json，
/// 重启后浏览器扩展无需重新配对。
/// </summary>
public sealed class EndpointInfo
{
    public const int DefaultPort = 18765;

    private EndpointInfo(string token) => Token = token;

    public string Token { get; }

    public int Port => DefaultPort;

    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SwiftDL");

    private static string EndpointFile => Path.Combine(DataDirectory, "endpoint.json");

    public static EndpointInfo LoadOrCreate()
    {
        Directory.CreateDirectory(DataDirectory);

        string? token = null;
        try
        {
            if (File.Exists(EndpointFile))
            {
                var saved = JsonSerializer.Deserialize<EndpointFileModel>(File.ReadAllText(EndpointFile));
                if (!string.IsNullOrWhiteSpace(saved?.Token) && saved.Token.Length >= 16)
                {
                    token = saved.Token;
                }
            }
        }
        catch (Exception)
        {
            // 文件损坏时重新生成配对码。
        }

        token ??= CreateToken();
        Write(token);
        return new EndpointInfo(token);
    }

    private static string CreateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(18);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static void Write(string token)
    {
        var model = new EndpointFileModel
        {
            Port = DefaultPort,
            Token = token,
            ProcessId = Environment.ProcessId,
            StartedAt = DateTimeOffset.Now
        };

        File.WriteAllText(
            EndpointFile,
            JsonSerializer.Serialize(model, new JsonSerializerOptions { WriteIndented = true }));
    }

    public sealed class EndpointFileModel
    {
        public int Port { get; set; }
        public string Token { get; set; } = string.Empty;
        public int ProcessId { get; set; }
        public DateTimeOffset StartedAt { get; set; }
    }
}
