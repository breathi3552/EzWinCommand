using System.Text;
using System.Text.Json;
using EzWin.Host.Auth;
using EzWin.Host.Plugins;
using EzWin.Host.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Devices;
internal sealed class DevicePersistenceException(Exception cause)
    : IOException("电脑无法保存配对信息，请检查电脑的数据目录后重试。", cause);


public class DeviceStore : IDeviceStore
{
    private static readonly object ProcessLock = new();
    private readonly ILogger<DeviceStore> _logger;
    private readonly string _filePath;
    private readonly List<PairedDeviceRecord> _devices = new();
    private readonly Dictionary<string, DateTimeOffset> _lastDiskPersistTime = new();
    private static readonly TimeSpan PersistThrottle = TimeSpan.FromSeconds(30);

    public DeviceStore(
        IOptions<AuthOptions> authOptions,
        IOptions<PluginOptions> pluginOptions,
        ILogger<DeviceStore> logger)
    {
        _logger = logger;

        var stateDir = HostStoragePaths.ResolveStateDirectory(authOptions.Value, pluginOptions.Value);
        _filePath = Path.Combine(stateDir, authOptions.Value.PairedDevicesFileName);
        LoadOrInitialize();
    }

    public IReadOnlyList<PairedDeviceRecord> GetAll()
    {
        lock (ProcessLock)
        {
            return _devices.Select(Clone).ToList();
        }
    }

    public PairedDeviceRecord? FindById(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return null;
        lock (ProcessLock)
        {
            var dev = _devices.FirstOrDefault(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
            return dev != null ? Clone(dev) : null;
        }
    }

    public PairedDeviceRecord? FindByKeyHash(string keyHash)
    {
        if (string.IsNullOrWhiteSpace(keyHash)) return null;
        lock (ProcessLock)
        {
            var dev = _devices.FirstOrDefault(d => string.Equals(d.KeyHash, keyHash, StringComparison.OrdinalIgnoreCase));
            return dev != null ? Clone(dev) : null;
        }
    }

    public void AddDevice(PairedDeviceRecord device)
    {
        ArgumentNullException.ThrowIfNull(device);
        lock (ProcessLock)
        {
            var index = _devices.FindIndex(d => string.Equals(d.DeviceId, device.DeviceId, StringComparison.OrdinalIgnoreCase));
            var previous = index < 0 ? null : _devices[index];
            if (previous == null) _devices.Add(Clone(device));
            else _devices[index] = Clone(device);
            try { SaveAtomic(); }
            catch (DevicePersistenceException)
            {
                if (previous == null) _devices.RemoveAt(_devices.Count - 1);
                else _devices[index] = previous;
                throw;
            }
            _lastDiskPersistTime[device.DeviceId] = DateTimeOffset.UtcNow;
        }
    }

    public bool UpdateDeviceName(string deviceId, string newName)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        lock (ProcessLock)
        {
            var dev = _devices.FirstOrDefault(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
            if (dev == null) return false;

            var previous = dev.DeviceName;
            dev.DeviceName = newName;
            try { SaveAtomic(); }
            catch (DevicePersistenceException)
            {
                dev.DeviceName = previous;
                throw;
            }
            return true;
        }
    }

    public bool RemoveDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        lock (ProcessLock)
        {
            var index = _devices.FindIndex(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;
            var previous = _devices[index];
            _devices.RemoveAt(index);
            try { SaveAtomic(); }
            catch (DevicePersistenceException)
            {
                _devices.Insert(index, previous);
                throw;
            }
            _lastDiskPersistTime.Remove(previous.DeviceId);
            return true;
        }
    }

    public void UpdateLastSeen(string deviceId, DateTimeOffset seenAt)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        lock (ProcessLock)
        {
            var dev = _devices.FirstOrDefault(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
            if (dev == null) return;

            dev.LastSeenAt = seenAt;

            // DEV-07: Throttle disk persistence (at most once every 30s per device)
            var shouldPersist = !_lastDiskPersistTime.TryGetValue(deviceId, out var lastPersisted) ||
                                (seenAt - lastPersisted) >= PersistThrottle;

            if (shouldPersist)
            {
                _lastDiskPersistTime[deviceId] = seenAt;
                // 最近活动时间只用于展示，写入故障已记录，不中断现有设备的控制。
                try { SaveAtomic(); }
                catch (DevicePersistenceException) { return; }
            }
        }
    }

    private void LoadOrInitialize()
    {
        lock (ProcessLock)
        {
            if (File.Exists(_filePath))
            {
                try
                {
                    var json = File.ReadAllText(_filePath, Encoding.UTF8);
                    var loaded = JsonSerializer.Deserialize<List<PairedDeviceRecord>>(json);
                    if (loaded != null && loaded.All(d => d != null && Guid.TryParse(d.DeviceId, out _) &&
                        !string.IsNullOrWhiteSpace(d.KeyHash) && !string.IsNullOrWhiteSpace(d.DeviceName)))
                    {
                        _devices.Clear();
                        _devices.AddRange(loaded);
                        _logger.LogInformation("Loaded {Count} paired devices from '{FilePath}'", _devices.Count, _filePath);
                        return;
                    }

                    throw new JsonException("配对设备记录不完整。");
                }
                catch (JsonException ex)
                {
                    var backup = $"{_filePath}.{Guid.NewGuid():N}.invalid";
                    File.Move(_filePath, backup);
                    _logger.LogWarning(ex, "配对文件损坏，原文件已保留在 {Path}，需要重新配对。", backup);
                }
            }

            _devices.Clear();
            SaveAtomic();
        }
    }

    private void SaveAtomic()
    {
        try
        {
            var json = JsonSerializer.Serialize(_devices, new JsonSerializerOptions { WriteIndented = true });
            AtomicFileWriter.WriteAllText(_filePath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Failed to persist devices to '{FilePath}'.", _filePath);
            throw new DevicePersistenceException(ex);
        }
    }

    private static PairedDeviceRecord Clone(PairedDeviceRecord r) => new()
    {
        DeviceId = r.DeviceId,
        DeviceName = r.DeviceName,
        CreatedAt = r.CreatedAt,
        LastSeenAt = r.LastSeenAt,
        KeyHash = r.KeyHash
    };
}
