using System.Text;
using System.Text.Json;
using EzWin.Host.Auth;
using EzWin.Host.Plugins;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Devices;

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

        var stateDir = authOptions.Value.StateDirectory;
        if (string.IsNullOrWhiteSpace(stateDir))
        {
            var dataDir = pluginOptions.Value.DataDirectory;
            stateDir = string.IsNullOrWhiteSpace(dataDir)
                ? Path.Combine(Directory.GetCurrentDirectory(), "data", "state")
                : Path.Combine(dataDir, "state");
        }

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
            _devices.RemoveAll(d => string.Equals(d.DeviceId, device.DeviceId, StringComparison.OrdinalIgnoreCase));
            _devices.Add(Clone(device));
            _lastDiskPersistTime[device.DeviceId] = DateTimeOffset.UtcNow;
            SaveAtomic();
        }
    }

    public bool UpdateDeviceName(string deviceId, string newName)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        lock (ProcessLock)
        {
            var dev = _devices.FirstOrDefault(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
            if (dev == null) return false;

            dev.DeviceName = newName ?? string.Empty;
            SaveAtomic();
            return true;
        }
    }

    public bool RemoveDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        lock (ProcessLock)
        {
            var removed = _devices.RemoveAll(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                _lastDiskPersistTime.Remove(deviceId);
                SaveAtomic();
            }
            return removed;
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
                SaveAtomic();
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
                    if (loaded != null)
                    {
                        _devices.Clear();
                        _devices.AddRange(loaded);
                        _logger.LogInformation("Loaded {Count} paired devices from '{FilePath}'", _devices.Count, _filePath);
                        return;
                    }

                    _logger.LogWarning("Paired devices file was empty or null. Initialized empty store.");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to parse paired devices file at '{FilePath}'. Resetting store.", _filePath);
                }
            }

            _devices.Clear();
            SaveAtomic();
        }
    }

    private void SaveAtomic()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(_devices, new JsonSerializerOptions { WriteIndented = true });
        var tempFile = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            File.WriteAllText(tempFile, json, Encoding.UTF8);

            for (int i = 0; i < 10; i++)
            {
                try
                {
                    if (File.Exists(_filePath))
                    {
                        File.Copy(tempFile, _filePath, overwrite: true);
                    }
                    else
                    {
                        File.Move(tempFile, _filePath);
                    }
                    return;
                }
                catch (Exception) when (i < 9)
                {
                    Thread.Sleep(25);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist devices to '{FilePath}'.", _filePath);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                try { File.Delete(tempFile); } catch { }
            }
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
