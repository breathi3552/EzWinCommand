using System.Net;
using System.Security.Cryptography;
using System.Text;
using EzWin.Host.Devices;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace EzWin.Host.Auth;

public class EzWinAuthMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<EzWinAuthMiddleware> _logger;

    public const string IsLoopbackItemKey = "IsLoopback";
    public const string CurrentDeviceIdItemKey = "CurrentDeviceId";

    public EzWinAuthMiddleware(RequestDelegate _next, ILogger<EzWinAuthMiddleware> logger)
    {
        this._next = _next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IDeviceStore deviceStore)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var isLoopback = DetermineIsLoopback(context);
        context.Items[IsLoopbackItemKey] = isLoopback;

        // 1. Admin & System management endpoints strictly require loopback
        if (path.StartsWith("/api/v3/admin", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/system", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/v3/system", StringComparison.OrdinalIgnoreCase))
        {
            if (!isLoopback)
            {
                _logger.LogWarning("Forbidden access to management endpoint '{Path}' from remote IP {RemoteIp}",
                    path, context.Connection.RemoteIpAddress);
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(new { message = "Management endpoints are restricted to local loopback." });
                return;
            }

            await _next(context);
            return;
        }

        // 2. Public unauthenticated endpoints
        if (IsPublicEndpoint(context.Request.Method, path))
        {
            await _next(context);
            return;
        }

        // Only enforce device auth on /api/v3 routes
        if (!path.StartsWith("/api/v3", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        // 3. Protected endpoints: authenticate Bearer token if present
        PairedDeviceRecord? authenticatedDevice = null;
        var authHeader = context.Request.Headers.Authorization.ToString();
        if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var token = authHeader["Bearer ".Length..].Trim();
            if (!string.IsNullOrWhiteSpace(token))
            {
                using var sha256 = SHA256.Create();
                var keyHash = Convert.ToHexString(sha256.ComputeHash(Encoding.UTF8.GetBytes(token)));
                authenticatedDevice = deviceStore.FindByKeyHash(keyHash);
            }
        }

        if (authenticatedDevice != null)
        {
            context.Items[CurrentDeviceIdItemKey] = authenticatedDevice.DeviceId;
            deviceStore.UpdateLastSeen(authenticatedDevice.DeviceId, DateTimeOffset.UtcNow);
        }

        // Remote requests MUST be authenticated with a valid device token
        if (!isLoopback)
        {
            if (authenticatedDevice == null)
            {
                _logger.LogWarning("Unauthorized access to '{Path}' from remote IP", path);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(new { message = "Unauthorized. Valid Bearer device key required." });
                return;
            }
        }

        await _next(context);
    }

    private static bool DetermineIsLoopback(HttpContext context)
    {
        var remoteIp = context.Connection.RemoteIpAddress;
        if (remoteIp == null)
        {
            // TestServer in-memory calls default to loopback
            return true;
        }

        return IPAddress.IsLoopback(remoteIp);
    }

    private static bool IsPublicEndpoint(string method, string path)
    {
        if (HttpMethods.IsGet(method) &&
            (string.Equals(path, "/ping", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(path, "/api/ping", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(path, "/api/v3/ping", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(path, "/api/v3/identity", StringComparison.OrdinalIgnoreCase) ||
             path.StartsWith("/api/v3/resources/", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (HttpMethods.IsPost(method) &&
            (string.Equals(path, "/api/pair/cancel", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(path, "/api/v3/pairing/cancel", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(path, "/api/v3/pairing/request", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(path, "/api/v3/pairing/complete", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }
}
