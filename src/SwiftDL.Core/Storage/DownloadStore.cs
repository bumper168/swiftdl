using System.Text.Json;
using Microsoft.Data.Sqlite;
using SwiftDL.Core.Models;

namespace SwiftDL.Core.Storage;

/// <summary>
/// SQLite 任务与分段持久化。所有访问通过单连接串行化，避免多线程写入冲突。
/// 数据库位于 %APPDATA%\SwiftDL\swiftdl.db，启用 WAL 以兼顾并发读取与写入性能。
/// </summary>
public sealed class DownloadStore : IDisposable
{
    private const int HistoryLimit = 200;

    private readonly SqliteConnection _connection;
    private readonly object _gate = new();

    public DownloadStore(string databasePath)
    {
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connection = new SqliteConnection($"Data Source={databasePath};Pooling=False");
        _connection.Open();
        Execute("PRAGMA journal_mode=WAL;");
        Execute("PRAGMA synchronous=NORMAL;");
        Execute("""
            CREATE TABLE IF NOT EXISTS tasks (
                id TEXT PRIMARY KEY,
                url TEXT NOT NULL,
                file_path TEXT NOT NULL,
                part_path TEXT NOT NULL DEFAULT '',
                status INTEGER NOT NULL,
                total_bytes INTEGER NOT NULL DEFAULT -1,
                downloaded_bytes INTEGER NOT NULL DEFAULT 0,
                etag TEXT NULL,
                last_modified TEXT NULL,
                supports_range INTEGER NOT NULL DEFAULT 0,
                connection_count INTEGER NOT NULL DEFAULT 0,
                error TEXT NULL,
                headers TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                priority INTEGER NOT NULL DEFAULT 3,
                connection_limit INTEGER NOT NULL DEFAULT 0
            );
            """);
        Execute("""
            CREATE TABLE IF NOT EXISTS segments (
                task_id TEXT NOT NULL,
                idx INTEGER NOT NULL,
                start_offset INTEGER NOT NULL,
                end_offset INTEGER NOT NULL,
                done_bytes INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (task_id, idx)
            );
            """);

        MigrateSchema();
    }

    /// <summary>旧版本数据库补列：缺 priority / connection_limit 时加上，避免老用户升级后读不到任务。</summary>
    private void MigrateSchema()
    {
        lock (_gate)
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var check = _connection.CreateCommand())
            {
                check.CommandText = "PRAGMA table_info(tasks);";
                using var reader = check.ExecuteReader();
                while (reader.Read())
                {
                    columns.Add(reader.GetString(1));
                }
            }

            if (!columns.Contains("priority"))
            {
                AddColumn("priority INTEGER NOT NULL DEFAULT 3");
            }

            if (!columns.Contains("connection_limit"))
            {
                AddColumn("connection_limit INTEGER NOT NULL DEFAULT 0");
            }
        }
    }

    private void AddColumn(string definition)
    {
        using var alter = _connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE tasks ADD COLUMN {definition};";
        alter.ExecuteNonQuery();
    }

    public void SaveTask(DownloadTask task)
    {
        lock (_gate)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO tasks (id, url, file_path, part_path, status, total_bytes, downloaded_bytes,
                                   etag, last_modified, supports_range, connection_count, error, headers,
                                   created_at, updated_at, priority, connection_limit)
                VALUES ($id, $url, $filePath, $partPath, $status, $total, $done,
                        $etag, $lastModified, $supportsRange, $connections, $error, $headers,
                        $createdAt, $updatedAt, $priority, $connectionLimit)
                ON CONFLICT(id) DO UPDATE SET
                    file_path = excluded.file_path,
                    part_path = excluded.part_path,
                    status = excluded.status,
                    total_bytes = excluded.total_bytes,
                    downloaded_bytes = excluded.downloaded_bytes,
                    etag = excluded.etag,
                    last_modified = excluded.last_modified,
                    supports_range = excluded.supports_range,
                    connection_count = excluded.connection_count,
                    error = excluded.error,
                    headers = excluded.headers,
                    updated_at = excluded.updated_at,
                    priority = excluded.priority,
                    connection_limit = excluded.connection_limit;
                """;
            command.Parameters.AddWithValue("$id", task.Id);
            command.Parameters.AddWithValue("$url", task.Url);
            command.Parameters.AddWithValue("$filePath", task.FilePath);
            command.Parameters.AddWithValue("$partPath", task.PartPath);
            command.Parameters.AddWithValue("$status", (int)task.Status);
            command.Parameters.AddWithValue("$total", task.TotalBytes);
            command.Parameters.AddWithValue("$done", task.DownloadedBytes);
            command.Parameters.AddWithValue("$etag", (object?)task.ETag ?? DBNull.Value);
            command.Parameters.AddWithValue("$lastModified", (object?)task.LastModified ?? DBNull.Value);
            command.Parameters.AddWithValue("$supportsRange", task.SupportsRange ? 1 : 0);
            command.Parameters.AddWithValue("$connections", task.ConnectionCount);
            command.Parameters.AddWithValue("$error", (object?)task.ErrorMessage ?? DBNull.Value);
            command.Parameters.AddWithValue("$headers", (object?)SerializeHeaders(task.RequestHeaders) ?? DBNull.Value);
            command.Parameters.AddWithValue("$createdAt", task.CreatedAt.ToString("O"));
            command.Parameters.AddWithValue("$updatedAt", task.UpdatedAt.ToString("O"));
            command.Parameters.AddWithValue("$priority", task.Priority);
            command.Parameters.AddWithValue("$connectionLimit", task.ConnectionLimit);
            command.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<DownloadTask> LoadTasks(int limit = HistoryLimit)
    {
        lock (_gate)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT id, url, file_path, part_path, status, total_bytes, downloaded_bytes,
                       etag, last_modified, supports_range, connection_count, error, headers,
                       created_at, updated_at, priority, connection_limit
                FROM tasks
                ORDER BY created_at DESC
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$limit", limit);

            var result = new List<DownloadTask>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                result.Add(ReadTask(reader));
            }

            return result;
        }
    }

    /// <summary>删除任务及其分段记录。</summary>
    public void DeleteTask(string taskId)
    {
        lock (_gate)
        {
            using (var command = _connection.CreateCommand())
            {
                command.CommandText = "DELETE FROM segments WHERE task_id = $id;";
                command.Parameters.AddWithValue("$id", taskId);
                command.ExecuteNonQuery();
            }

            using (var command = _connection.CreateCommand())
            {
                command.CommandText = "DELETE FROM tasks WHERE id = $id;";
                command.Parameters.AddWithValue("$id", taskId);
                command.ExecuteNonQuery();
            }
        }
    }

    public IReadOnlyList<DownloadSegment> LoadSegments(string taskId)
    {
        lock (_gate)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT idx, start_offset, end_offset, done_bytes
                FROM segments
                WHERE task_id = $id
                ORDER BY idx;
                """;
            command.Parameters.AddWithValue("$id", taskId);

            var result = new List<DownloadSegment>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                result.Add(new DownloadSegment
                {
                    TaskId = taskId,
                    Index = reader.GetInt32(0),
                    Start = reader.GetInt64(1),
                    End = reader.GetInt64(2),
                    DoneBytes = reader.GetInt64(3)
                });
            }

            return result;
        }
    }

    /// <summary>用最新切块结果覆盖保存（新任务或重新探测后）。</summary>
    public void ReplaceSegments(string taskId, IEnumerable<DownloadSegment> segments)
    {
        lock (_gate)
        {
            using var transaction = _connection.BeginTransaction();

            using (var delete = _connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText = "DELETE FROM segments WHERE task_id = $id;";
                delete.Parameters.AddWithValue("$id", taskId);
                delete.ExecuteNonQuery();
            }

            using (var insert = _connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO segments (task_id, idx, start_offset, end_offset, done_bytes)
                    VALUES ($id, $idx, $start, $end, $done);
                    """;
                var pId = insert.Parameters.Add("$id", SqliteType.Text);
                var pIndex = insert.Parameters.Add("$idx", SqliteType.Integer);
                var pStart = insert.Parameters.Add("$start", SqliteType.Integer);
                var pEnd = insert.Parameters.Add("$end", SqliteType.Integer);
                var pDone = insert.Parameters.Add("$done", SqliteType.Integer);
                pId.Value = taskId;

                foreach (var segment in segments)
                {
                    pIndex.Value = segment.Index;
                    pStart.Value = segment.Start;
                    pEnd.Value = segment.End;
                    pDone.Value = segment.DoneBytes;
                    insert.ExecuteNonQuery();
                }
            }

            transaction.Commit();
        }
    }

    /// <summary>批量更新分段进度（断点信息）。</summary>
    public void SaveSegments(IEnumerable<DownloadSegment> segments)
    {
        lock (_gate)
        {
            using var transaction = _connection.BeginTransaction();
            using var command = _connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO segments (task_id, idx, start_offset, end_offset, done_bytes)
                VALUES ($id, $idx, $start, $end, $done)
                ON CONFLICT(task_id, idx) DO UPDATE SET
                    start_offset = excluded.start_offset,
                    end_offset = excluded.end_offset,
                    done_bytes = excluded.done_bytes;
                """;
            var pId = command.Parameters.Add("$id", SqliteType.Text);
            var pIndex = command.Parameters.Add("$idx", SqliteType.Integer);
            var pStart = command.Parameters.Add("$start", SqliteType.Integer);
            var pEnd = command.Parameters.Add("$end", SqliteType.Integer);
            var pDone = command.Parameters.Add("$done", SqliteType.Integer);

            foreach (var segment in segments)
            {
                pId.Value = segment.TaskId;
                pIndex.Value = segment.Index;
                pStart.Value = segment.Start;
                pEnd.Value = segment.End;
                pDone.Value = segment.DoneBytes;
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    public void DeleteSegments(string taskId)
    {
        lock (_gate)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM segments WHERE task_id = $id;";
            command.Parameters.AddWithValue("$id", taskId);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>只清理超出保留数量的已完成/已取消记录，未完成任务始终保留可续传信息。</summary>
    public void TrimHistory()
    {
        lock (_gate)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                DELETE FROM segments WHERE task_id IN (
                    SELECT id FROM tasks
                    WHERE status IN (3, 5)
                      AND id NOT IN (SELECT id FROM tasks ORDER BY created_at DESC LIMIT $limit)
                );
                DELETE FROM tasks
                WHERE status IN (3, 5)
                  AND id NOT IN (SELECT id FROM tasks ORDER BY created_at DESC LIMIT $limit);
                """;
            command.Parameters.AddWithValue("$limit", HistoryLimit);
            command.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _connection.Dispose();
        }
    }

    private void Execute(string sql)
    {
        lock (_gate)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
    }

    private static DownloadTask ReadTask(SqliteDataReader reader)
    {
        var statusValue = reader.GetInt32(4);
        if (!Enum.IsDefined(typeof(DownloadStatus), statusValue))
        {
            statusValue = (int)DownloadStatus.Paused;
        }

        return new DownloadTask
        {
            Id = reader.GetString(0),
            Url = reader.GetString(1),
            FilePath = reader.GetString(2),
            PartPath = reader.GetString(3),
            Status = (DownloadStatus)statusValue,
            TotalBytes = reader.GetInt64(5),
            DownloadedBytes = reader.GetInt64(6),
            ETag = reader.IsDBNull(7) ? null : reader.GetString(7),
            LastModified = reader.IsDBNull(8) ? null : reader.GetString(8),
            SupportsRange = reader.GetInt32(9) != 0,
            ConnectionCount = reader.GetInt32(10),
            ErrorMessage = reader.IsDBNull(11) ? null : reader.GetString(11),
            RequestHeaders = DeserializeHeaders(reader.IsDBNull(12) ? null : reader.GetString(12)),
            CreatedAt = DateTime.TryParse(reader.GetString(13), out var created) ? created : DateTime.Now,
            UpdatedAt = DateTime.TryParse(reader.GetString(14), out var updated) ? updated : DateTime.Now,
            Priority = reader.FieldCount > 15 && !reader.IsDBNull(15) ? reader.GetInt32(15) : DownloadTask.NormalPriority,
            ConnectionLimit = reader.FieldCount > 16 && !reader.IsDBNull(16) ? reader.GetInt32(16) : 0
        };
    }

    private static string? SerializeHeaders(IReadOnlyDictionary<string, string>? headers) =>
        headers is null || headers.Count == 0
            ? null
            : JsonSerializer.Serialize(headers);

    private static IReadOnlyDictionary<string, string>? DeserializeHeaders(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return headers is { Count: > 0 } ? headers : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
