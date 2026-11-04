namespace EzWin.Host.Devices;

public interface IDeviceStore
{
    IReadOnlyList<PairedDeviceRecord> GetAll();
    PairedDeviceRecord? FindById(string deviceId);
    PairedDeviceRecord? FindByKeyHash(string keyHash);
    void AddDevice(PairedDeviceRecord device);
    bool UpdateDeviceName(string deviceId, string newName);
    bool RemoveDevice(string deviceId);
    void UpdateLastSeen(string deviceId, DateTimeOffset seenAt);
}
