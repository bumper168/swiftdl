using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SwiftDL.Core.Scheduling;

/// <summary>
/// 按「物理磁盘」限流的闸门：同一块盘上同时开工的下载任务数受限。
///
/// 为什么按物理盘而不是盘符：一块 SSD 分了 C、D、E、F 四个卷时，盘符限流等于给了四份额度，
/// 该抢的磁盘还是照抢。这里用 <c>IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS</c> 把卷映射到磁盘号，
/// 拿不到才退回按卷根算。
///
/// 容量按磁盘类型自动定：可移动盘 / 机械盘 = 1，固态盘不限，识别不出来按不限处理。
/// 识别失败不影响下载，只是不做额外收紧。
/// </summary>
public sealed class VolumeGate : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Gate> _gates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, int> _capacityOf;
    private readonly Func<string, int?> _diskOf;
    private bool _disposed;

    private sealed class Gate
    {
        public int Capacity;
        public int Active;
    }

    private sealed class Lease(VolumeGate owner, string key) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                owner.Exit(key);
            }
        }
    }

    /// <param name="capacityOf">卷根 → 容量，默认按磁盘类型判断，仅测试时可替换。</param>
    /// <param name="diskOf">卷根 → 物理磁盘号，默认查系统，仅测试时可替换。</param>
    public VolumeGate(Func<string, int>? capacityOf = null, Func<string, int?>? diskOf = null)
    {
        _capacityOf = capacityOf ?? DetectCapacity;
        _diskOf = diskOf ?? DiskNumberOf;
    }

    /// <summary>路径所在的卷根（<c>C:\</c>）；拿不到时返回空串（不限流）。</summary>
    public static string RootOf(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            return Path.GetPathRoot(full) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>限流用的键：优先物理磁盘号，其次卷根。</summary>
    public string KeyOf(string path)
    {
        var root = RootOf(path);
        if (root.Length == 0)
        {
            return string.Empty;
        }

        return _keys.GetOrAdd(root, r =>
        {
            try
            {
                var disk = _diskOf(r);
                return disk is null ? r : "disk:" + disk.Value;
            }
            catch
            {
                return r;
            }
        });
    }

    /// <summary>这块盘现在还能不能再开一个任务。</summary>
    public bool HasCapacity(string path)
    {
        var key = KeyOf(path);
        if (key.Length == 0)
        {
            return true;
        }

        lock (_gate)
        {
            var gate = GetOrAdd(key, RootOf(path));
            return gate.Active < gate.Capacity;
        }
    }

    /// <summary>占一个名额；占不到（或该盘不限流）时返回 null。返回值必须 Dispose。</summary>
    public IDisposable? Enter(string path)
    {
        var key = KeyOf(path);
        if (key.Length == 0)
        {
            return null;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return null;
            }

            var gate = GetOrAdd(key, RootOf(path));
            if (gate.Active >= gate.Capacity)
            {
                return null;
            }

            gate.Active++;
            return new Lease(this, key);
        }
    }

    /// <summary>当前占用与容量，供界面或日志观察。</summary>
    public (int Active, int Capacity) State(string path)
    {
        var key = KeyOf(path);
        if (key.Length == 0)
        {
            return (0, int.MaxValue);
        }

        lock (_gate)
        {
            var gate = GetOrAdd(key, RootOf(path));
            return (gate.Active, gate.Capacity);
        }
    }

    private Gate GetOrAdd(string key, string root)
    {
        if (_gates.TryGetValue(key, out var gate))
        {
            return gate;
        }

        gate = new Gate { Capacity = Math.Max(1, _capacityOf(root)) };
        _gates[key] = gate;
        return gate;
    }

    private void Exit(string key)
    {
        lock (_gate)
        {
            if (_gates.TryGetValue(key, out var gate) && gate.Active > 0)
            {
                gate.Active--;
            }
        }
    }

    /// <summary>
    /// 按磁盘类型定容量：
    /// 可移动盘 / 网络盘 / 机械盘 = 1（并发写只会让磁头来回跳）；
    /// 固态盘 = 不限（本来就是随机读写，限了反而拖慢总吞吐）。
    /// 任何一步失败都退回「不限」，绝不因为识别不出就限制用户。
    /// </summary>
    private static int DetectCapacity(string root)
    {
        try
        {
            var drive = new DriveInfo(root);
            if (drive.DriveType is DriveType.Removable or DriveType.Network)
            {
                return 1;
            }

            return SeeksPenalty(root) ? 1 : int.MaxValue;
        }
        catch
        {
            return int.MaxValue;
        }
    }

    // ---------------- Windows 设备查询 ----------------

    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint IoctlVolumeGetDiskExtents = 0x00560000;
    private const int StorageDeviceSeekPenaltyProperty = 7;
    private const uint FileShareReadWrite = 0x3;
    private const uint OpenExisting = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct StoragePropertyQuery
    {
        public int PropertyId;
        public int QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceSeekPenaltyDescriptor
    {
        public uint Version;
        public uint Size;
        [MarshalAs(UnmanagedType.Bool)] public bool IncursSeekPenalty;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint controlCode,
        ref StoragePropertyQuery inBuffer,
        uint inBufferSize,
        out DeviceSeekPenaltyDescriptor outBuffer,
        uint outBufferSize,
        out uint bytesReturned,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControlRaw(
        SafeFileHandle device,
        uint controlCode,
        IntPtr inBuffer,
        uint inBufferSize,
        IntPtr outBuffer,
        uint outBufferSize,
        out uint bytesReturned,
        IntPtr overlapped);

    private static SafeFileHandle OpenVolume(string root)
    {
        // C:\ → \\.\C:（卷句柄，0 权限即可查询属性）
        var device = @"\\.\" + root.TrimEnd('\\');
        return CreateFileW(device, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
    }

    /// <summary>卷所在的物理磁盘号；多个 extent（跨盘卷）取第一个。查询失败返回 null。</summary>
    private static int? DiskNumberOf(string root)
    {
        try
        {
            using var handle = OpenVolume(root);
            if (handle.IsInvalid)
            {
                return null;
            }

            // VOLUME_DISK_EXTENTS: ULONG NumberOfDiskExtents + DISK_EXTENT[]（24 字节一个）
            var size = 8 + 24 * 8;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!DeviceIoControlRaw(handle, IoctlVolumeGetDiskExtents, IntPtr.Zero, 0, buffer, (uint)size, out _, IntPtr.Zero))
                {
                    return null;
                }

                var extents = Marshal.ReadInt32(buffer);
                if (extents <= 0)
                {
                    return null;
                }

                // 第一个 DISK_EXTENT 的第一个字段就是 DiskNumber
                return Marshal.ReadInt32(buffer, 8);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>true = 机械盘（会寻道）。打不开设备时按固态处理，不额外限流。</summary>
    private static bool SeeksPenalty(string root)
    {
        try
        {
            using var handle = OpenVolume(root);
            if (handle.IsInvalid)
            {
                return false;
            }

            var query = new StoragePropertyQuery
            {
                PropertyId = StorageDeviceSeekPenaltyProperty,
                QueryType = 0,
                AdditionalParameters = 0
            };

            var ok = DeviceIoControl(
                handle,
                IoctlStorageQueryProperty,
                ref query,
                (uint)Marshal.SizeOf<StoragePropertyQuery>(),
                out var descriptor,
                (uint)Marshal.SizeOf<DeviceSeekPenaltyDescriptor>(),
                out _,
                IntPtr.Zero);

            return ok && descriptor.IncursSeekPenalty;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _gates.Clear();
        }

        _keys.Clear();
    }
}