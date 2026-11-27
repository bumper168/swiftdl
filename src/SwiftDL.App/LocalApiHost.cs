using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using SwiftDL.Core;
using SwiftDL.Core.Models;

namespace SwiftDL.App;

/// <summary>
/// 只监听 127.0.0.1 的本地 HTTP 服务，供浏览器扩展提交下载链接。
/// 所有 /api 请求都需要 X-SwiftDL-Token；/api/pair 免配对码但只接受扩展来源，
/// 同时拒绝来自普通网页的 Origin，避免被网页利用。
/// </summary>
public sealed class LocalApiHost
{
    private readonly DownloadManager _manager;
    private readonly EndpointInfo _endpoint;
    private readonly Func<string, string?, string?>? _confirmDownload;
    private WebApplication? _app;

    public LocalApiHost(
        DownloadManager manager,
        EndpointInfo endpoint,
        Func<string, string?, string?>? confirmDownload = null)
    {
        _manager = manager;
        _endpoint = endpoint;
        _confirmDownload = confirmDownload;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(EndpointInfo.DataDirectory);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(LocalApiHost).Assembly.GetName().Name,
            EnvironmentName = "Production",
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{_endpoint.Port}");

        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            var origin = context.Request.Headers.Origin.ToString();

            // 只接受回环 Host，防止 DNS 重绑定把外部域名解析到 127.0.0.1 后借用本地接口。
            var host = context.Request.Host.Host;
            if (!(host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                  host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                  host.Equals("::1", StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "Host 不被允许" });
                return;
            }

            // 扩展的跨域预检：只放行扩展来源。
            if (HttpMethods.IsOptions(context.Request.Method))
            {
                if (IsExtensionOrigin(origin))
                {
                    context.Response.Headers.AccessControlAllowOrigin = origin;
                    context.Response.Headers.AccessControlAllowHeaders = "content-type, x-swiftdl-token";
                    context.Response.Headers.AccessControlAllowMethods = "GET, POST, OPTIONS";
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                }
                else
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                }

                return;
            }

            if (!context.Request.Path.StartsWithSegments("/api"))
            {
                await next();
                return;
            }

            if (origin.Length > 0 && !IsExtensionOrigin(origin))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "来源不被允许" });
                return;
            }

            // 扩展零配置配对：免配对码，但必须来自扩展来源（普通网页 Origin 已在上面被拒绝）。
            if (context.Request.Path.StartsWithSegments("/api/pair"))
            {
                if (!IsExtensionOrigin(origin))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { error = "只允许浏览器扩展配对" });
                    return;
                }

                await next();
                return;
            }

            if (!string.Equals(
                    context.Request.Headers["X-SwiftDL-Token"].ToString(),
                    _endpoint.Token,
                    StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { error = "配对码无效" });
                return;
            }

            await next();
        });

        app.MapGet("/api/ping", () => Results.Ok(new
        {
            ok = true,
            app = "SwiftDL",
            port = _endpoint.Port
        }));

        app.MapPost("/api/pair", () => Results.Ok(new
        {
            token = _endpoint.Token,
            port = _endpoint.Port,
            app = "SwiftDL"
        }));

        app.MapGet("/api/tasks/{id}", (string id) =>
        {
            var task = _manager.Tasks.FirstOrDefault(item => item.Id == id);
            if (task is null)
            {
                return Results.NotFound(new { error = "任务不存在" });
            }

            return Results.Ok(new
            {
                id = task.Id,
                status = task.Status.ToString(),
                error = task.ErrorMessage
            });
        });

        app.MapGet("/api/tasks", () => Results.Ok(
            _manager.Tasks.Select(task => new
            {
                id = task.Id,
                fileName = task.FileName,
                status = task.Status.ToString(),
                totalBytes = task.TotalBytes,
                downloadedBytes = task.DownloadedBytes,
                speed = task.SpeedBytesPerSecond,
                progress = task.Progress,
                error = task.ErrorMessage,
                filePath = task.FilePath,
                priority = task.Priority
            })));

        app.MapPost("/api/tasks/{id}/pause", (string id) => ControlTask(id, _manager.Pause));
        app.MapPost("/api/tasks/{id}/resume", (string id) => ControlTask(id, _manager.Resume));
        app.MapPost("/api/tasks/{id}/cancel", (string id) => ControlTask(id, _manager.Cancel));
        app.MapPost("/api/tasks/{id}/priority", (string id, PriorityRequest request) =>
        {
            if (_manager.Tasks.All(task => task.Id != id))
            {
                return Results.NotFound(new { error = "任务不存在" });
            }

            _manager.SetPriority(id, request.Priority);
            return Results.Ok(new { ok = true });
        });

        app.MapPost("/api/download", (DownloadRequest request) =>
        {
            if (string.IsNullOrWhiteSpace(request.Url))
            {
                return Results.BadRequest(new { error = "缺少 url 参数" });
            }

            var url = request.Url.Trim();

            // 浏览器扩展提交的下载先在界面上确认（可修改保存位置），避免误点后直接在后台下载。
            // 带 autoStart=true 的调用（例如 LinkSift 批量推送直链）跳过确认，直接按默认保存目录开始。
            string? targetPath = null;
            if (request.AutoStart != true && _confirmDownload is not null)
            {
                targetPath = _confirmDownload(url, request.FileName);
                if (string.IsNullOrWhiteSpace(targetPath))
                {
                    return Results.Conflict(new { error = "已取消下载" });
                }
            }

            try
            {
                var task = targetPath is null
                    ? _manager.Enqueue(url, request.FileName, request.Headers, request.Priority ?? DownloadTask.NormalPriority, request.ConnectionLimit ?? 0)
                    : _manager.EnqueueAt(url, targetPath, request.Headers, request.Priority ?? DownloadTask.NormalPriority, request.ConnectionLimit ?? 0);
                return Results.Ok(new
                {
                    id = task.Id,
                    fileName = task.FileName,
                    filePath = task.FilePath
                });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/torrent", (TorrentRequest request) =>
        {
            if (string.IsNullOrWhiteSpace(request.Path))
            {
                return Results.BadRequest(new { error = "缺少 path 参数" });
            }

            var torrentFile = request.Path.Trim();
            if (!File.Exists(torrentFile))
            {
                return Results.NotFound(new { error = "找不到 torrent 文件" });
            }

            // 与浏览器提交一致：先确认保存目录，再创建任务。
            string? targetDirectory = null;
            if (_confirmDownload is not null)
            {
                targetDirectory = _confirmDownload(torrentFile, Path.GetFileName(torrentFile));
                if (string.IsNullOrWhiteSpace(targetDirectory))
                {
                    return Results.Conflict(new { error = "已取消下载" });
                }
            }

            try
            {
                var task = _manager.EnqueueTorrentFile(torrentFile, targetDirectory);
                return Results.Ok(new
                {
                    id = task.Id,
                    fileName = task.FileName,
                    filePath = task.FilePath
                });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        _app = app;
        await app.StartAsync(cancellationToken);
    }

    public async Task StopAsync()
    {
        if (_app is null)
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await _app.StopAsync(timeout.Token);
            await _app.DisposeAsync();
        }
        catch (OperationCanceledException)
        {
            // 停止超时直接退出进程。
        }
        finally
        {
            _app = null;
        }
    }

    private IResult ControlTask(string id, Action<string> action)
    {
        if (_manager.Tasks.All(task => task.Id != id))
        {
            return Results.NotFound(new { error = "任务不存在" });
        }

        action(id);
        return Results.Ok(new { ok = true });
    }

    private static bool IsExtensionOrigin(string origin) =>
        origin.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) ||
        origin.StartsWith("moz-extension://", StringComparison.OrdinalIgnoreCase) ||
        origin.StartsWith("safari-web-extension://", StringComparison.OrdinalIgnoreCase);
}

public sealed record DownloadRequest(
    string? Url,
    string? FileName,
    Dictionary<string, string>? Headers,
    bool? AutoStart = null,
    int? Priority = null,
    int? ConnectionLimit = null);

public sealed record PriorityRequest(int Priority);

public sealed record TorrentRequest(string? Path);
