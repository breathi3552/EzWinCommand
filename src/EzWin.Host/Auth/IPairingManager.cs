using EzWin.Protocol;

namespace EzWin.Host.Auth;

public enum PairingCompletionStatus
{
    Success,
    NotFound,
    Cancelled,
    Expired,
    ServerIdMismatch,
    LockedOut,
    CodeMismatch
}

public class PairingCompletionResult
{
    public PairingCompletionStatus Status { get; set; }
    public string? DeviceId { get; set; }
    public string? DeviceKey { get; set; }
    public string? ServerId { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public string? ErrorMessage { get; set; }
}

public interface IPairingManager
{
    PairingRequestResponse CreateRequest(string deviceName);
    IReadOnlyList<AdminPairingRequestDto> GetAdminRequests();
    bool CancelRequest(string pairingRequestId);
    PairingCompletionResult CompletePairing(string pairingId, string serverId, string code);
}
