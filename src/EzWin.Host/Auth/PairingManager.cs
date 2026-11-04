using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using EzWin.Host.Devices;
using EzWin.Host.Identity;
using EzWin.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Auth;

public class PairingManager : IPairingManager
{
    private class SessionState
    {
        public string PairingId { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
        public int FailedAttempts { get; set; }
        public DateTimeOffset? LockedUntil { get; set; }
        public string Status { get; set; } = "Pending"; // Pending, Locked, Cancelled, Consumed
    }

    private readonly AuthOptions _options;
    private readonly IServerIdentityStore _identityStore;
    private readonly IDeviceStore _deviceStore;
    private readonly ILogger<PairingManager> _logger;
    private readonly ConcurrentDictionary<string, SessionState> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public PairingManager(
        IOptions<AuthOptions> options,
        IServerIdentityStore identityStore,
        IDeviceStore deviceStore,
        ILogger<PairingManager> logger)
    {
        _options = options.Value;
        _identityStore = identityStore;
        _deviceStore = deviceStore;
        _logger = logger;
    }

    public PairingRequestResponse CreateRequest(string deviceName)
    {
        var pairingId = Guid.NewGuid().ToString("N");
        var code = RandomNumberGenerator.GetInt32(0, 10000).ToString("D4");
        var now = DateTimeOffset.UtcNow;
        var timeout = Math.Max(1, _options.PairingTimeoutSeconds);
        var expiresAt = now.AddSeconds(timeout);

        var session = new SessionState
        {
            PairingId = pairingId,
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? "Unknown Device" : deviceName.Trim(),
            Code = code,
            CreatedAt = now,
            ExpiresAt = expiresAt,
            Status = "Pending"
        };

        _sessions[pairingId] = session;
        _logger.LogInformation("Created pairing request {PairingId} for '{DeviceName}', expires at {ExpiresAt}",
            pairingId, session.DeviceName, expiresAt);

        return new PairingRequestResponse
        {
            PairingId = pairingId,
            DeviceName = session.DeviceName,
            Status = "Pending",
            ExpiresAt = expiresAt
        };
    }

    public IReadOnlyList<AdminPairingRequestDto> GetAdminRequests()
    {
        var now = DateTimeOffset.UtcNow;
        var list = new List<AdminPairingRequestDto>();

        foreach (var session in _sessions.Values)
        {
            // Determine active/effective status
            var status = session.Status;
            if (status != "Cancelled" && status != "Consumed")
            {
                if (now > session.ExpiresAt)
                {
                    status = "Expired";
                }
                else if (session.LockedUntil.HasValue && session.LockedUntil.Value > now)
                {
                    status = "Locked";
                }
                else
                {
                    status = "Pending";
                }
            }

            var remaining = (int)Math.Max(0, (session.ExpiresAt - now).TotalSeconds);

            list.Add(new AdminPairingRequestDto
            {
                PairingId = session.PairingId,
                DeviceName = session.DeviceName,
                Code = session.Code,
                Status = status,
                CreatedAt = session.CreatedAt,
                ExpiresAt = session.ExpiresAt,
                SecondsRemaining = remaining,
                FailedAttempts = session.FailedAttempts,
                LockedUntil = session.LockedUntil
            });
        }

        return list.OrderByDescending(r => r.CreatedAt).ToList();
    }

    public bool CancelRequest(string pairingId)
    {
        if (string.IsNullOrWhiteSpace(pairingId)) return false;

        if (_sessions.TryGetValue(pairingId, out var session))
        {
            lock (session)
            {
                if (session.Status == "Consumed") return false;
                session.Status = "Cancelled";
                _logger.LogInformation("Cancelled pairing request {PairingId}", pairingId);
                return true;
            }
        }

        return false;
    }

    public PairingCompletionResult CompletePairing(string pairingId, string serverId, string code)
    {
        if (string.IsNullOrWhiteSpace(pairingId) || !_sessions.TryGetValue(pairingId, out var session))
        {
            return new PairingCompletionResult
            {
                Status = PairingCompletionStatus.NotFound,
                ErrorMessage = "Pairing session not found."
            };
        }

        var now = DateTimeOffset.UtcNow;

        lock (session)
        {
            if (session.Status == "Cancelled")
            {
                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.Cancelled,
                    ErrorMessage = "Pairing session has been cancelled."
                };
            }

            if (session.Status == "Consumed")
            {
                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.NotFound,
                    ErrorMessage = "Pairing session has already been completed."
                };
            }

            if (now > session.ExpiresAt)
            {
                session.Status = "Expired";
                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.Expired,
                    ErrorMessage = "Pairing session has expired."
                };
            }

            var currentServerId = _identityStore.Identity.ServerId;
            if (!string.Equals(serverId, currentServerId, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Pairing {PairingId} rejected: ServerId mismatch. Provided={Provided}, Current={Current}",
                    pairingId, serverId, currentServerId);
                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.ServerIdMismatch,
                    ErrorMessage = "Target ServerId does not match current host."
                };
            }

            // Check lockout
            if (session.LockedUntil.HasValue && session.LockedUntil.Value > now)
            {
                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.LockedOut,
                    FailedAttempts = session.FailedAttempts,
                    LockedUntil = session.LockedUntil,
                    ErrorMessage = $"Pairing is locked due to too many failed attempts until {session.LockedUntil.Value:O}."
                };
            }

            // Verify Code
            if (!string.Equals(session.Code, code, StringComparison.Ordinal))
            {
                session.FailedAttempts++;
                _logger.LogWarning("Pairing {PairingId} wrong code attempt #{Count}", pairingId, session.FailedAttempts);

                if (session.FailedAttempts >= _options.MaxFailedAttempts)
                {
                    var lockDuration = Math.Max(5, _options.LockoutSeconds);
                    session.LockedUntil = now.AddSeconds(lockDuration);
                    session.Status = "Locked";
                    _logger.LogWarning("Pairing {PairingId} locked for {Seconds}s after {Count} failed attempts.",
                        pairingId, lockDuration, session.FailedAttempts);

                    return new PairingCompletionResult
                    {
                        Status = PairingCompletionStatus.LockedOut,
                        FailedAttempts = session.FailedAttempts,
                        LockedUntil = session.LockedUntil,
                        ErrorMessage = $"Too many failed attempts. Locked out for {lockDuration} seconds."
                    };
                }

                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.CodeMismatch,
                    FailedAttempts = session.FailedAttempts,
                    ErrorMessage = "Invalid pairing code."
                };
            }

            // Successful pairing!
            session.Status = "Consumed";

            var keyBytes = RandomNumberGenerator.GetBytes(32);
            var deviceKey = Convert.ToHexString(keyBytes).ToLowerInvariant();

            using var sha256 = SHA256.Create();
            var keyHash = Convert.ToHexString(sha256.ComputeHash(Encoding.UTF8.GetBytes(deviceKey)));

            var deviceId = Guid.NewGuid().ToString();

            var deviceRecord = new PairedDeviceRecord
            {
                DeviceId = deviceId,
                DeviceName = session.DeviceName,
                CreatedAt = now,
                LastSeenAt = now,
                KeyHash = keyHash
            };

            _deviceStore.AddDevice(deviceRecord);
            _logger.LogInformation("Successfully paired device '{DeviceName}' ({DeviceId})", session.DeviceName, deviceId);

            return new PairingCompletionResult
            {
                Status = PairingCompletionStatus.Success,
                DeviceId = deviceId,
                DeviceKey = deviceKey,
                ServerId = currentServerId
            };
        }
    }
}
