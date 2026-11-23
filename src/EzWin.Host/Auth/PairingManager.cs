using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using EzWin.Host.Devices;
using EzWin.Host.Identity;
using EzWin.Host.State;
using EzWin.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Auth;

public class PairingManager : IPairingManager, IDisposable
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
        public string Status { get; set; } = "Pending"; // Pending, Locked, Cancelled, Consumed, Expired
    }

    private readonly AuthOptions _options;
    private readonly IServerIdentityStore _identityStore;
    private readonly IDeviceStore _deviceStore;
    private readonly IStateHub _stateHub;
    private readonly ILogger<PairingManager> _logger;
    private readonly ConcurrentDictionary<string, SessionState> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _cleanupLoopTask;
    private bool _disposed;

    public PairingManager(
        IOptions<AuthOptions> options,
        IServerIdentityStore identityStore,
        IDeviceStore deviceStore,
        IStateHub stateHub,
        ILogger<PairingManager> logger)
    {
        _options = options.Value;
        _identityStore = identityStore;
        _deviceStore = deviceStore;
        _stateHub = stateHub;
        _logger = logger;
        _cleanupLoopTask = Task.Run(() => RunCleanupLoopAsync(_cts.Token));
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

        // PAIR-03: pairing.code_generated MUST only be broadcast to local loopback management subscribers!
        _stateHub.BroadcastEvent("pairing.code_generated", new
        {
            requestId = pairingId,
            pairingId = pairingId,
            code = code,
            deviceName = session.DeviceName,
            clientType = "mobile",
            expiresAt = expiresAt
        }, loopbackOnly: true);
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
                // PAIR-10: allow cancelling Pending AND Locked requests
                if (session.Status is "Pending" or "Locked")
                {
                    session.Status = "Cancelled";
                    session.Code = string.Empty; // PAIR-11: wipe plaintext code
                    _logger.LogInformation("Cancelled pairing request {PairingId}", pairingId);

                    _stateHub.BroadcastEvent("pairing.cancelled", new
                    {
                        requestId = pairingId,
                        pairingId = pairingId,
                        deviceName = session.DeviceName,
                        message = "Pairing request cancelled."
                    });

                    return true;
                }
                return false;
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
                ErrorMessage = "配对会话不存在或已过期。"
            };
        }

        var now = DateTimeOffset.UtcNow;

        lock (session)
        {
            if (session.Status == "Cancelled")
            {
                session.Code = string.Empty;
                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.Cancelled,
                    ErrorMessage = "配对会话已被取消。"
                };
            }

            if (session.Status == "Consumed")
            {
                session.Code = string.Empty;
                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.NotFound,
                    ErrorMessage = "配对会话已被完成。"
                };
            }

            if (now > session.ExpiresAt || session.Status == "Expired")
            {
                session.Status = "Expired";
                session.Code = string.Empty; // PAIR-11: wipe plaintext code
                _stateHub.BroadcastEvent("pairing.expired", new
                {
                    requestId = pairingId,
                    pairingId = pairingId,
                    deviceName = session.DeviceName,
                    message = "配对会话已过期。"
                });

                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.Expired,
                    ErrorMessage = "配对会话已过期。"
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
                    ErrorMessage = "目标服务器 ID 与当前宿主不匹配。"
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
                    ErrorMessage = $"尝试错误次数过多，已被锁定至 {session.LockedUntil.Value:yyyy-MM-dd HH:mm:ss}。"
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

                    _stateHub.BroadcastEvent("pairing.locked", new
                    {
                        requestId = pairingId,
                        pairingId = pairingId,
                        deviceName = session.DeviceName,
                        lockedUntil = session.LockedUntil,
                        message = $"输入错误次数过多，已临时锁定 {lockDuration} 秒。"
                    });

                    return new PairingCompletionResult
                    {
                        Status = PairingCompletionStatus.LockedOut,
                        FailedAttempts = session.FailedAttempts,
                        LockedUntil = session.LockedUntil,
                        ErrorMessage = $"输入错误次数过多，已临时锁定 {lockDuration} 秒。"
                    };
                }

                var remaining = Math.Max(0, _options.MaxFailedAttempts - session.FailedAttempts);
                _stateHub.BroadcastEvent("pairing.failed", new
                {
                    requestId = pairingId,
                    pairingId = pairingId,
                    deviceName = session.DeviceName,
                    remainingAttempts = remaining,
                    failedAttempts = session.FailedAttempts,
                    message = "配对码无效或不正确。"
                });

                return new PairingCompletionResult
                {
                    Status = PairingCompletionStatus.CodeMismatch,
                    FailedAttempts = session.FailedAttempts,
                    ErrorMessage = "配对码无效或不正确。"
                };
            }

            // Successful pairing!
            session.Status = "Consumed";
            session.Code = string.Empty; // PAIR-11: wipe plaintext code immediately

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

            _stateHub.BroadcastEvent("pairing.succeeded", new
            {
                requestId = pairingId,
                pairingId = pairingId,
                deviceId = deviceId,
                deviceName = session.DeviceName,
                message = "设备配对成功。"
            });

            return new PairingCompletionResult
            {
                Status = PairingCompletionStatus.Success,
                DeviceId = deviceId,
                DeviceKey = deviceKey,
                ServerId = currentServerId
            };
        }
    }

    private async Task RunCleanupLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(ct)) break;
            }
            catch (OperationCanceledException)
            {
                break;
            }

            CheckExpirationsAndPrune(DateTimeOffset.UtcNow);
        }
    }

    private void CheckExpirationsAndPrune(DateTimeOffset now)
    {
        foreach (var session in _sessions.Values)
        {
            lock (session)
            {
                if ((session.Status is "Pending" or "Locked") && now > session.ExpiresAt)
                {
                    session.Status = "Expired";
                    session.Code = string.Empty; // PAIR-11: wipe plaintext code
                    _stateHub.BroadcastEvent("pairing.expired", new
                    {
                        requestId = session.PairingId,
                        pairingId = session.PairingId,
                        deviceName = session.DeviceName,
                        message = "Pairing request expired."
                    });
                }
                else if (session.Status is "Consumed" or "Cancelled" or "Expired")
                {
                    session.Code = string.Empty;
                    // Prune historical terminal records after 5 minutes or if too many
                    if (now - session.ExpiresAt > TimeSpan.FromMinutes(5) || _sessions.Count > 100)
                    {
                        _sessions.TryRemove(session.PairingId, out _);
                    }
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }
}
