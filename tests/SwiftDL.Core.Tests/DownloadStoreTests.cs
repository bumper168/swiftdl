using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core.Tests;

public sealed class DownloadStoreTests
{
    [Fact]
    public void SaveTask_LoadTask_RoundTripsAllFields()
    {
        using var directory = new TestDirectory();
        using var store = new DownloadStore(directory.File("swiftdl.db"));

        var createdAt = new DateTime(2026, 5, 1, 12, 30, 0, DateTimeKind.Local);
        var task = new DownloadTask
        {
            Id = "task-1",
            Url = "https://example.com/file.bin",
            FilePath = directory.File("file.bin"),
            PartPath = directory.File("file.bin.swiftdl"),
            RequestHeaders = new Dictionary<string, string> { ["Cookie"] = "sid=abc", ["Referer"] = "https://example.com" },
            Status = DownloadStatus.Paused,
            TotalBytes = 1024,
            DownloadedBytes = 512,
            ETag = "\"etag-1\"",
            LastModified = "Mon, 01 Jan 2026 00:00:00 GMT",
            SupportsRange = true,
            ConnectionCount = 8,
            ErrorMessage = "上次失败",
            CreatedAt = createdAt
        };

        store.SaveTask(task);

        var loaded = Assert.Single(store.LoadTasks());
        Assert.Equal(task.Id, loaded.Id);
        Assert.Equal(task.Url, loaded.Url);
        Assert.Equal(task.FilePath, loaded.FilePath);
        Assert.Equal(task.PartPath, loaded.PartPath);
        Assert.Equal(DownloadStatus.Paused, loaded.Status);
        Assert.Equal(1024, loaded.TotalBytes);
        Assert.Equal(512, loaded.DownloadedBytes);
        Assert.Equal("\"etag-1\"", loaded.ETag);
        Assert.Equal("Mon, 01 Jan 2026 00:00:00 GMT", loaded.LastModified);
        Assert.True(loaded.SupportsRange);
        Assert.Equal(8, loaded.ConnectionCount);
        Assert.Equal("上次失败", loaded.ErrorMessage);
        Assert.Equal(createdAt.ToString("O"), loaded.CreatedAt.ToString("O"));
        Assert.Equal("sid=abc", loaded.RequestHeaders!["Cookie"]);
        Assert.Equal("https://example.com", loaded.RequestHeaders["Referer"]);
    }

    [Fact]
    public void SaveTask_Twice_UpdatesInsteadOfDuplicating()
    {
        using var directory = new TestDirectory();
        using var store = new DownloadStore(directory.File("swiftdl.db"));

        var task = CreateTask(directory, "task-1");
        store.SaveTask(task);

        task.Status = DownloadStatus.Completed;
        task.DownloadedBytes = 4096;
        store.SaveTask(task);

        var loaded = Assert.Single(store.LoadTasks());
        Assert.Equal(DownloadStatus.Completed, loaded.Status);
        Assert.Equal(4096, loaded.DownloadedBytes);
    }

    [Fact]
    public void Segments_ReplaceLoadAndUpdate()
    {
        using var directory = new TestDirectory();
        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var task = CreateTask(directory, "task-1");
        store.SaveTask(task);

        store.ReplaceSegments(task.Id,
        [
            new DownloadSegment { TaskId = task.Id, Index = 0, Start = 0, End = 999 },
            new DownloadSegment { TaskId = task.Id, Index = 1, Start = 1000, End = 1999 }
        ]);

        var loaded = store.LoadSegments(task.Id);
        Assert.Equal(2, loaded.Count);
        Assert.Equal(0, loaded[0].Start);
        Assert.Equal(1999, loaded[1].End);
        Assert.All(loaded, segment => Assert.Equal(0, segment.DoneBytes));

        loaded[0].DoneBytes = 400;
        loaded[1].DoneBytes = 1000;
        store.SaveSegments(loaded);

        var updated = store.LoadSegments(task.Id);
        Assert.Equal(400, updated[0].DoneBytes);
        Assert.Equal(1000, updated[1].DoneBytes);
        Assert.True(updated[1].IsCompleted);
    }

    [Fact]
    public void DeleteTask_RemovesTaskAndSegments()
    {
        using var directory = new TestDirectory();
        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var task = CreateTask(directory, "task-1");
        store.SaveTask(task);
        store.ReplaceSegments(task.Id, [new DownloadSegment { TaskId = task.Id, Index = 0, Start = 0, End = 99 }]);

        store.DeleteTask(task.Id);

        Assert.Empty(store.LoadTasks());
        Assert.Empty(store.LoadSegments(task.Id));
    }

    [Fact]
    public void TrimHistory_KeepsUnfinishedTasks()
    {
        using var directory = new TestDirectory();
        using var store = new DownloadStore(directory.File("swiftdl.db"));

        var paused = CreateTask(directory, "paused", new DateTime(2020, 1, 1));
        paused.Status = DownloadStatus.Paused;
        store.SaveTask(paused);

        for (var i = 0; i < 205; i++)
        {
            var completed = CreateTask(directory, $"done-{i}", new DateTime(2021, 1, 1).AddMinutes(i));
            completed.Status = DownloadStatus.Completed;
            store.SaveTask(completed);
        }

        store.TrimHistory();

        var remaining = store.LoadTasks(500);
        Assert.Equal(201, remaining.Count);
        Assert.Contains(remaining, task => task.Id == paused.Id);
        Assert.Equal(200, remaining.Count(task => task.Status == DownloadStatus.Completed));
    }

    private static DownloadTask CreateTask(TestDirectory directory, string id, DateTime? createdAt = null)
    {
        var filePath = directory.File(id + ".bin");
        return new DownloadTask
        {
            Id = id,
            Url = "https://example.com/" + id,
            FilePath = filePath,
            PartPath = filePath + ".swiftdl",
            CreatedAt = createdAt ?? DateTime.Now
        };
    }
}
