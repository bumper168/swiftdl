using System.Collections.Concurrent;
using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core.Tests;

public sealed class DownloadManagerTests
{
    [Fact]
    public async Task MaxConcurrentTasks_IsRespected()
    {
        using var directory = new TestDirectory();
        var store = new DownloadStore(directory.File("swiftdl.db"));
        var fake = new FakeDownloadService();
        var manager = new DownloadManager(
            fake,
            store,
            new AppSettings { SaveDirectory = directory.Root, MaxConcurrentTasks = 2 });

        try
        {
            var tasks = Enumerable.Range(0, 4)
                .Select(index => manager.Enqueue($"https://example.com/file{index}.bin"))
                .ToList();

            using var cts = new CancellationTokenSource();
            var run = manager.RunAsync(cts.Token);

            await TestFiles.WaitUntilAsync(() => fake.StartedCount >= 2);
            Assert.Equal(2, fake.MaxActive);

            // 释放一个运行中的任务，应只启动一个新的任务。
            foreach (var started in tasks.Where(task => fake.HasStarted(task.Id)).ToList())
            {
                fake.Release(started.Id);
            }

            await TestFiles.WaitUntilAsync(() => fake.StartedCount >= 3);
            Assert.Equal(2, fake.MaxActive);

            foreach (var task in tasks)
            {
                fake.Release(task.Id);
            }

            await TestFiles.WaitUntilAsync(() => tasks.All(task => task.Status == DownloadStatus.Completed));

            cts.Cancel();
            await IgnoreCancellationAsync(run);
        }
        finally
        {
            manager.Dispose();
        }
    }

    [Fact]
    public async Task PausedQueuedTask_DoesNotStartUntilResumed()
    {
        using var directory = new TestDirectory();
        var store = new DownloadStore(directory.File("swiftdl.db"));
        var fake = new FakeDownloadService();
        var manager = new DownloadManager(
            fake,
            store,
            new AppSettings { SaveDirectory = directory.Root, MaxConcurrentTasks = 1 });

        try
        {
            var first = manager.Enqueue("https://example.com/first.bin");
            var second = manager.Enqueue("https://example.com/second.bin");

            using var cts = new CancellationTokenSource();
            var run = manager.RunAsync(cts.Token);

            await TestFiles.WaitUntilAsync(() => fake.HasStarted(first.Id));

            manager.Pause(second.Id);
            Assert.Equal(DownloadStatus.Paused, second.Status);

            fake.Release(first.Id);
            await TestFiles.WaitUntilAsync(() => first.Status == DownloadStatus.Completed);

            await Task.Delay(300);
            Assert.False(fake.HasStarted(second.Id));
            Assert.Equal(DownloadStatus.Paused, second.Status);

            manager.Resume(second.Id);
            await TestFiles.WaitUntilAsync(() => fake.HasStarted(second.Id));
            fake.Release(second.Id);
            await TestFiles.WaitUntilAsync(() => second.Status == DownloadStatus.Completed);

            cts.Cancel();
            await IgnoreCancellationAsync(run);
        }
        finally
        {
            manager.Dispose();
        }
    }

    [Fact]
    public async Task CancelRunningTask_DeletesTemporaryFile()
    {
        using var directory = new TestDirectory();
        var store = new DownloadStore(directory.File("swiftdl.db"));
        var fake = new FakeDownloadService
        {
            BeforeWait = (task, _) =>
            {
                File.WriteAllText(task.PartPath, "partial");
                return Task.CompletedTask;
            }
        };

        var manager = new DownloadManager(
            fake,
            store,
            new AppSettings { SaveDirectory = directory.Root, MaxConcurrentTasks = 1 });

        try
        {
            var task = manager.Enqueue("https://example.com/cancel.bin");

            using var cts = new CancellationTokenSource();
            var run = manager.RunAsync(cts.Token);

            await TestFiles.WaitUntilAsync(() => fake.HasStarted(task.Id));
            await TestFiles.WaitUntilAsync(() => File.Exists(task.PartPath));

            manager.Cancel(task.Id);

            await TestFiles.WaitUntilAsync(() => task.Status == DownloadStatus.Canceled);
            Assert.Equal(0, task.DownloadedBytes);
            Assert.False(File.Exists(task.PartPath));
            Assert.Empty(store.LoadSegments(task.Id));

            cts.Cancel();
            await IgnoreCancellationAsync(run);
        }
        finally
        {
            manager.Dispose();
        }
    }

    [Fact]
    public async Task Restore_TurnsInterruptedTaskIntoPaused_WhenAutoResumeDisabled()
    {
        using var directory = new TestDirectory();
        var database = directory.File("swiftdl.db");

        using (var seed = new DownloadStore(database))
        {
            seed.SaveTask(CreatePersistedTask(directory, DownloadStatus.Downloading));
        }

        var store = new DownloadStore(database);
        var fake = new FakeDownloadService();
        var manager = new DownloadManager(
            fake,
            store,
            new AppSettings
            {
                SaveDirectory = directory.Root,
                MaxConcurrentTasks = 1,
                AutoResumeOnStartup = false
            });

        try
        {
            var restored = Assert.Single(manager.Tasks);
            Assert.Equal(DownloadStatus.Paused, restored.Status);

            using var cts = new CancellationTokenSource();
            var run = manager.RunAsync(cts.Token);

            await Task.Delay(400);
            Assert.Equal(DownloadStatus.Paused, restored.Status);
            Assert.Equal(0, fake.StartedCount);

            cts.Cancel();
            await IgnoreCancellationAsync(run);
        }
        finally
        {
            manager.Dispose();
        }
    }

    [Fact]
    public async Task Restore_ResumesInterruptedTask_WhenAutoResumeEnabled()
    {
        using var directory = new TestDirectory();
        var database = directory.File("swiftdl.db");

        using (var seed = new DownloadStore(database))
        {
            seed.SaveTask(CreatePersistedTask(directory, DownloadStatus.Downloading));
        }

        var store = new DownloadStore(database);
        var fake = new FakeDownloadService();
        var manager = new DownloadManager(
            fake,
            store,
            new AppSettings
            {
                SaveDirectory = directory.Root,
                MaxConcurrentTasks = 1,
                AutoResumeOnStartup = true
            });

        try
        {
            var restored = Assert.Single(manager.Tasks);
            Assert.Equal(DownloadStatus.Paused, restored.Status);

            using var cts = new CancellationTokenSource();
            var run = manager.RunAsync(cts.Token);

            await TestFiles.WaitUntilAsync(() => fake.HasStarted(restored.Id));
            fake.Release(restored.Id);
            await TestFiles.WaitUntilAsync(() => restored.Status == DownloadStatus.Completed);

            cts.Cancel();
            await IgnoreCancellationAsync(run);
        }
        finally
        {
            manager.Dispose();
        }
    }

    [Fact]
    public void Remove_KeepsDownloadedFile_WhenDeleteFilesFalse()
    {
        using var directory = new TestDirectory();
        var store = new DownloadStore(directory.File("swiftdl.db"));
        using var manager = new DownloadManager(
            new FakeDownloadService(),
            store,
            new AppSettings { SaveDirectory = directory.Root, MaxConcurrentTasks = 1 });

        var task = manager.Enqueue("https://example.com/keep.bin");
        File.WriteAllText(task.FilePath, "data");
        DownloadTask? removed = null;
        manager.TaskRemoved += (_, changed) => removed = changed;

        manager.Remove(task.Id, deleteFiles: false);

        Assert.Empty(manager.Tasks);
        Assert.Empty(store.LoadTasks());
        Assert.True(File.Exists(task.FilePath));
        Assert.Same(task, removed);
    }

    [Fact]
    public void Remove_DeletesDownloadedFile_WhenDeleteFilesTrue()
    {
        using var directory = new TestDirectory();
        var store = new DownloadStore(directory.File("swiftdl.db"));
        using var manager = new DownloadManager(
            new FakeDownloadService(),
            store,
            new AppSettings { SaveDirectory = directory.Root, MaxConcurrentTasks = 1 });

        var task = manager.Enqueue("https://example.com/delete.bin");
        File.WriteAllText(task.FilePath, "data");

        manager.Remove(task.Id, deleteFiles: true);

        Assert.Empty(manager.Tasks);
        Assert.Empty(store.LoadTasks());
        Assert.False(File.Exists(task.FilePath));
    }

    [Fact]
    public void EnqueueAt_UsesChosenPath()
    {
        using var directory = new TestDirectory();
        var store = new DownloadStore(directory.File("swiftdl.db"));
        using var manager = new DownloadManager(
            new FakeDownloadService(),
            store,
            new AppSettings { SaveDirectory = directory.Root, MaxConcurrentTasks = 1 });

        var target = directory.File(Path.Combine("nested", "chosen.bin"));
        var task = manager.EnqueueAt("https://example.com/chosen.bin", target);

        Assert.Equal(Path.GetFullPath(target), task.FilePath);
        Assert.Equal(task.FilePath + ".swiftdl", task.PartPath);
        Assert.Contains(task, manager.Tasks);
    }

    [Fact]
    public void GetSuggestedPath_AvoidsExistingFile()
    {
        using var directory = new TestDirectory();
        var store = new DownloadStore(directory.File("swiftdl.db"));
        using var manager = new DownloadManager(
            new FakeDownloadService(),
            store,
            new AppSettings { SaveDirectory = directory.Root, MaxConcurrentTasks = 1 });

        File.WriteAllText(directory.File("file.bin"), "data");

        var suggested = manager.GetSuggestedPath("https://example.com/file.bin", null);

        Assert.EndsWith("file (1).bin", suggested);
    }

    private static DownloadTask CreatePersistedTask(TestDirectory directory, DownloadStatus status)
    {
        var filePath = directory.File("interrupted.bin");
        return new DownloadTask
        {
            Url = "https://example.com/interrupted.bin",
            FilePath = filePath,
            PartPath = filePath + ".swiftdl",
            Status = status,
            TotalBytes = 4096,
            DownloadedBytes = 1024
        };
    }

    private static async Task IgnoreCancellationAsync(Task run)
    {
        try
        {
            await run;
        }
        catch (OperationCanceledException)
        {
            // 应用退出时的正常取消。
        }
    }

    /// <summary>可控的下载执行器：每个任务在 Release 之前一直挂起，用于验证调度行为。</summary>
    private sealed class FakeDownloadService : IDownloadService
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource> _gates = new();
        private readonly ConcurrentDictionary<string, byte> _started = new();
        private int _active;
        private int _maxActive;
        private int _startedCount;

        public Func<DownloadTask, CancellationToken, Task>? BeforeWait { get; init; }

        public int StartedCount => Volatile.Read(ref _startedCount);

        public int MaxActive => Volatile.Read(ref _maxActive);

        public bool HasStarted(string taskId) => _started.ContainsKey(taskId);

        public void Release(string taskId) => Gate(taskId).TrySetResult();

        public async Task DownloadAsync(
            DownloadTask task,
            IProgress<DownloadProgress>? progress,
            CancellationToken cancellationToken)
        {
            _started[task.Id] = 0;
            Interlocked.Increment(ref _startedCount);

            var active = Interlocked.Increment(ref _active);
            UpdateMaxActive(active);

            try
            {
                if (BeforeWait is not null)
                {
                    await BeforeWait(task, cancellationToken);
                }

                await Gate(task.Id).Task.WaitAsync(cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        private TaskCompletionSource Gate(string taskId) =>
            _gates.GetOrAdd(taskId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        private void UpdateMaxActive(int value)
        {
            var current = Volatile.Read(ref _maxActive);
            while (value > current)
            {
                var previous = Interlocked.CompareExchange(ref _maxActive, value, current);
                if (previous == current)
                {
                    return;
                }

                current = previous;
            }
        }
    }
}
