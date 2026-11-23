using System.Text.Json;
using EzWin.Host.Storage;
using EzWin.Host.Auth;
using EzWin.Host.Devices;
using EzWin.Host.Discovery;
using EzWin.Host.Execution;
using EzWin.Host.Hosting;
using EzWin.Host.Identity;
using EzWin.Host.Plugins;
using EzWin.Host.Resources;
using EzWin.Host.State;
using EzWin.Protocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Api;

public static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapEzWinApi(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v3");
        // Health Check (Public - SYS-15)
        endpoints.MapGet("/ping", (IServerIdentityStore identityStore, IOptions<MdnsOptions> mdnsOptions, HttpContext context, IServer? server) =>
        {
            var port = ResolveCurrentPort(server, context, mdnsOptions);
            return Results.Ok(new PingResponse
            {
                Status = "ok",
                ServerId = identityStore.Identity.ServerId,
                ServerName = identityStore.Identity.DisplayName,
                Port = port,
                ApiVersion = "v1"
            });
        });

        endpoints.MapGet("/api/ping", (IServerIdentityStore identityStore, IOptions<MdnsOptions> mdnsOptions, HttpContext context, IServer? server) =>
        {
            var port = ResolveCurrentPort(server, context, mdnsOptions);
            return Results.Ok(new PingResponse
            {
                Status = "ok",
                ServerId = identityStore.Identity.ServerId,
                ServerName = identityStore.Identity.DisplayName,
                Port = port,
                ApiVersion = "v1"
            });
        });

        group.MapGet("/ping", (IServerIdentityStore identityStore, IOptions<MdnsOptions> mdnsOptions, HttpContext context, IServer? server) =>
        {
            var port = ResolveCurrentPort(server, context, mdnsOptions);
            return Results.Ok(new PingResponse
            {
                Status = "ok",
                ServerId = identityStore.Identity.ServerId,
                ServerName = identityStore.Identity.DisplayName,
                Port = port,
                ApiVersion = "v1"
            });
        });


        // Identity (Public)
        group.MapGet("/identity", (
            IServerIdentityStore identityStore,
            IOptions<MdnsOptions> mdnsOptions,
            HttpContext context,
            IServer? server) =>
        {
            var id = identityStore.Identity;
            int? resolvedPort = null;

            var addressesFeature = server?.Features.Get<IServerAddressesFeature>()
                ?? context.Features.Get<IServerAddressesFeature>();

            if (addressesFeature != null && addressesFeature.Addresses.Count > 0)
            {
                foreach (var address in addressesFeature.Addresses)
                {
                    if (TryParsePort(address, out var port))
                    {
                        resolvedPort = port;
                        break;
                    }
                }
            }

            if (resolvedPort == null || resolvedPort <= 0)
            {
                resolvedPort = mdnsOptions.Value?.Port > 0 ? mdnsOptions.Value.Port : 8080;
            }

            var addresses = MdnsAdvertiser.GetValidLanIPv4Addresses()
                .Select(ip => ip.ToString())
                .ToList();

            return Results.Ok(new ServerIdentityResponse
            {
                ServerId = id.ServerId,
                DisplayName = id.DisplayName,
                ProtocolVersion = id.ProtocolVersion,
                Port = resolvedPort,
                Addresses = addresses
            });
        });

        // Pairing (Public)
        var pairingGroup = group.MapGroup("/pairing");

        pairingGroup.MapPost("/request", (PairingRequest req, IPairingManager pairingManager) =>
        {
            var response = pairingManager.CreateRequest(req?.DeviceName ?? string.Empty);
            return Results.Ok(response);
        });

        pairingGroup.MapPost("/complete", (PairingCompleteRequest req, IPairingManager pairingManager) =>
        {
            if (req == null || string.IsNullOrWhiteSpace(req.PairingId) || string.IsNullOrWhiteSpace(req.Code))
            {
                return Results.BadRequest(new { message = "Invalid pairing payload." });
            }

            var result = pairingManager.CompletePairing(req.PairingId, req.ServerId, req.Code);
            return result.Status switch
            {
                PairingCompletionStatus.Success => Results.Ok(new PairingCompleteResponse
                {
                    DeviceId = result.DeviceId!,
                    DeviceKey = result.DeviceKey!,
                    ServerId = result.ServerId!,
                    ProtocolVersion = "v3"
                }),
                PairingCompletionStatus.LockedOut => Results.Json(new
                {
                    message = result.ErrorMessage,
                    failedAttempts = result.FailedAttempts,
                    lockedUntil = result.LockedUntil
                }, statusCode: StatusCodes.Status429TooManyRequests),
                PairingCompletionStatus.NotFound => Results.NotFound(new { message = result.ErrorMessage }),
                PairingCompletionStatus.Cancelled => Results.BadRequest(new { message = result.ErrorMessage }),
                PairingCompletionStatus.Expired => Results.BadRequest(new { message = result.ErrorMessage }),
                PairingCompletionStatus.ServerIdMismatch => Results.BadRequest(new { message = result.ErrorMessage }),
                PairingCompletionStatus.CodeMismatch => Results.BadRequest(new
                {
                    message = result.ErrorMessage,
                    failedAttempts = result.FailedAttempts
                }),
                _ => Results.BadRequest(new { message = result.ErrorMessage })
            };
        });
        pairingGroup.MapPost("/cancel", (PairingCancelRequest req, IPairingManager pairingManager) =>
        {
            var id = req?.RequestId ?? req?.PairingId;
            if (string.IsNullOrWhiteSpace(id))
            {
                return Results.BadRequest(new { message = "requestId is required." });
            }

            var success = pairingManager.CancelRequest(id);
            if (!success)
            {
                return Results.NotFound(new { message = "Pairing request not found or cannot be cancelled." });
            }

            return Results.Ok(new { success = true });
        });

        endpoints.MapPost("/api/pair/cancel", (PairingCancelRequest req, IPairingManager pairingManager) =>
        {
            var id = req?.RequestId ?? req?.PairingId;
            if (string.IsNullOrWhiteSpace(id))
            {
                return Results.BadRequest(new { message = "requestId is required." });
            }

            var success = pairingManager.CancelRequest(id);
            if (!success)
            {
                return Results.NotFound(new { message = "Pairing request not found or cannot be cancelled." });
            }

            return Results.Ok(new { success = true });
        });

        // Devices Management
        var devicesGroup = group.MapGroup("/devices");

        devicesGroup.MapGet("/", (HttpContext context, IDeviceStore deviceStore) =>
        {
            var isLoopback = context.Items.TryGetValue(EzWinAuthMiddleware.IsLoopbackItemKey, out var lb) && (bool)lb!;
            var currentDeviceId = context.Items.TryGetValue(EzWinAuthMiddleware.CurrentDeviceIdItemKey, out var cdId) ? (string?)cdId : null;

            var records = deviceStore.GetAll();
            var dtos = records.Select(r => new DeviceDto
            {
                DeviceId = r.DeviceId,
                DeviceName = r.DeviceName,
                CreatedAt = r.CreatedAt,
                LastSeenAt = r.LastSeenAt,
                IsCurrent = !isLoopback && currentDeviceId != null && string.Equals(r.DeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase)
            }).ToList();

            return Results.Ok(new DeviceListResponse { Devices = dtos });
        });

        static IResult UpdateDeviceHandler(
            string deviceId,
            UpdateDeviceRequest req,
            HttpContext context,
            IDeviceStore deviceStore,
            IStateHub stateHub)
        {
            var isLoopback = context.Items.TryGetValue(EzWinAuthMiddleware.IsLoopbackItemKey, out var lb) && (bool)lb!;
            var currentDeviceId = context.Items.TryGetValue(EzWinAuthMiddleware.CurrentDeviceIdItemKey, out var cdId) ? (string?)cdId : null;

            // Non-loopback clients are strictly forbidden from modifying other devices
            if (!isLoopback && !string.Equals(currentDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                return Results.Json(new { message = "Forbidden. 远端客户端无权修改其他设备信息。" }, statusCode: StatusCodes.Status403Forbidden);
            }

            if (string.IsNullOrWhiteSpace(req?.DeviceName))
            {
                return Results.BadRequest(new { message = "Device name cannot be empty." });
            }

            var updated = deviceStore.UpdateDeviceName(deviceId, req.DeviceName);
            if (!updated)
            {
                return Results.NotFound(new { message = $"Device '{deviceId}' not found." });
            }

            var record = deviceStore.FindById(deviceId);
            stateHub.BroadcastEvent("device.updated", new
            {
                deviceId = record!.DeviceId,
                deviceName = record.DeviceName
            });

            return Results.Ok(new DeviceDto
            {
                DeviceId = record.DeviceId,
                DeviceName = record.DeviceName,
                CreatedAt = record.CreatedAt,
                LastSeenAt = record.LastSeenAt,
                IsCurrent = !isLoopback && currentDeviceId != null && string.Equals(record.DeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase)
            });
        }

        static IResult DeleteDeviceHandler(
            string deviceId,
            HttpContext context,
            IDeviceStore deviceStore,
            IStateHub stateHub)
        {
            var isLoopback = context.Items.TryGetValue(EzWinAuthMiddleware.IsLoopbackItemKey, out var lb) && (bool)lb!;
            var currentDeviceId = context.Items.TryGetValue(EzWinAuthMiddleware.CurrentDeviceIdItemKey, out var cdId) ? (string?)cdId : null;

            // Non-loopback clients are strictly forbidden from revoking other devices
            if (!isLoopback && !string.Equals(currentDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                return Results.Json(new { message = "Forbidden. 远端客户端无权撤销其他设备授权。" }, statusCode: StatusCodes.Status403Forbidden);
            }

            var removed = deviceStore.RemoveDevice(deviceId);
            if (!removed)
            {
                return Results.NotFound(new { message = $"Device '{deviceId}' not found." });
            }

            // Invalidate all active SSE connections for this device immediately
            stateHub.DisconnectDevice(deviceId);

            stateHub.BroadcastEvent("device.revoked", new
            {
                deviceId = deviceId
            });

            return Results.Ok(new { success = true });
        }

        devicesGroup.MapPut("/{deviceId}", UpdateDeviceHandler);
        devicesGroup.MapDelete("/{deviceId}", DeleteDeviceHandler);

        // Also map /api/v3/admin/devices for desktop admin compatibility
        var adminDevicesGroup = group.MapGroup("/admin/devices");
        adminDevicesGroup.MapGet("/", (HttpContext context, IDeviceStore deviceStore) =>
        {
            var isLoopback = context.Items.TryGetValue(EzWinAuthMiddleware.IsLoopbackItemKey, out var lb) && (bool)lb!;
            var currentDeviceId = context.Items.TryGetValue(EzWinAuthMiddleware.CurrentDeviceIdItemKey, out var cdId) ? (string?)cdId : null;

            var records = deviceStore.GetAll();
            var dtos = records.Select(r => new DeviceDto
            {
                DeviceId = r.DeviceId,
                DeviceName = r.DeviceName,
                CreatedAt = r.CreatedAt,
                LastSeenAt = r.LastSeenAt,
                IsCurrent = !isLoopback && currentDeviceId != null && string.Equals(r.DeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase)
            }).ToList();

            return Results.Ok(new DeviceListResponse { Devices = dtos });
        });
        adminDevicesGroup.MapPut("/{deviceId}", UpdateDeviceHandler);
        adminDevicesGroup.MapDelete("/{deviceId}", DeleteDeviceHandler);

        group.MapGet("/catalog", (PluginManager pluginManager) =>
        {
            var catalog = pluginManager.GetCatalog();
            return Results.Ok(catalog);
        });

        group.MapGet("/state", (IStateHub stateHub) =>
        {
            var snapshot = stateHub.GetSnapshot();
            return Results.Ok(snapshot);
        });

        group.MapGet("/events", async (
            HttpContext context,
            IStateHub stateHub,
            [FromQuery] long? since,
            CancellationToken cancellationToken) =>
        {
            if (!since.HasValue && context.Request.Headers.TryGetValue("Last-Event-ID", out var lastEventIdHeader))
            {
                if (long.TryParse(lastEventIdHeader, out var parsedId))
                {
                    since = parsedId;
                }
            }

            var deviceId = context.Items.TryGetValue(EzWinAuthMiddleware.CurrentDeviceIdItemKey, out var devId)
                ? (string?)devId
                : null;

            context.Response.Headers.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";

            var isLoopback = context.Items.TryGetValue(EzWinAuthMiddleware.IsLoopbackItemKey, out var lb) && (bool)lb!;
            var isLoopbackManagement = isLoopback && string.IsNullOrWhiteSpace(deviceId);

            await stateHub.SubscribeAsync(context.Response, since, deviceId, isLoopbackManagement, cancellationToken);
        });

        group.MapGet("/resources/{hash}", (string hash, IResourceStore resourceStore, HttpContext context) =>
        {
            if (!resourceStore.TryGet(hash, out var item) || item == null)
            {
                return Results.NotFound();
            }

            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.Bytes(item.Content, contentType: item.ContentType);
        });

        group.MapPost("/commands/{pluginId}/{commandId}", async (
            string pluginId,
            string commandId,
            HttpRequest request,
            ICommandDispatcher dispatcher) =>
        {
            string? body = null;
            if (request.ContentLength > 0 || request.Headers.ContentType.Count > 0)
            {
                using var reader = new StreamReader(request.Body);
                body = await reader.ReadToEndAsync();
            }

            // We explicitly do NOT pass request.HttpContext.RequestAborted as cancellation token.
            // Server execution is protected and decoupled from client HTTP connection termination.
            var result = await dispatcher.DispatchAsync(pluginId, commandId, body, CancellationToken.None);

            return result.ErrorCode switch
            {
                "PLUGIN_NOT_FOUND" => Results.NotFound(result),
                "PLUGIN_DISABLED" => Results.BadRequest(result),
                "COMMAND_NOT_FOUND" => Results.NotFound(result),
                "INVALID_ARGUMENTS" => Results.BadRequest(result),
                "TIMEOUT" => Results.Json(result, statusCode: StatusCodes.Status504GatewayTimeout),
                _ => Results.Ok(result)
            };
        });

        var adminGroup = group.MapGroup("/admin");

        adminGroup.MapGet("/pairing/requests", (IPairingManager pairingManager) =>
        {
            var requests = pairingManager.GetAdminRequests();
            return Results.Ok(new AdminPairingListResponse { Requests = requests.ToList() });
        });

        adminGroup.MapPost("/pairing/requests/{pairingId}/cancel", (string pairingId, IPairingManager pairingManager) =>
        {
            var success = pairingManager.CancelRequest(pairingId);
            if (!success)
            {
                return Results.NotFound(new { message = "Pairing request not found or cannot be cancelled." });
            }
            return Results.Ok(new { success = true });
        });

        adminGroup.MapGet("/plugins", (PluginManager pluginManager) =>
        {
            var result = pluginManager.GetAdminPlugins();
            return Results.Ok(result);
        });

        adminGroup.MapPost("/plugins/{pluginId}/enable", async (string pluginId, PluginManager pluginManager) =>
        {
            var result = await pluginManager.EnablePluginAsync(pluginId);
            if (result.Status == "NotFound") return Results.NotFound(result);
            return Results.Ok(result);
        });

        adminGroup.MapPost("/plugins/{pluginId}/disable", async (string pluginId, PluginManager pluginManager) =>
        {
            var result = await pluginManager.DisablePluginAsync(pluginId);
            if (result.Status == "NotFound") return Results.NotFound(result);
            return Results.Ok(result);
        });

        adminGroup.MapPost("/plugins/{pluginId}/uninstall", async (string pluginId, PluginManager pluginManager) =>
        {
            var result = await pluginManager.UninstallPluginAsync(pluginId);
            if (!result.Success && result.Message?.Contains("not found", StringComparison.OrdinalIgnoreCase) == true)
            {
                return Results.NotFound(result);
            }
            if (!result.Success)
            {
                return Results.BadRequest(result);
            }
            return Results.Ok(result);
        });

        adminGroup.MapDelete("/plugins/{pluginId}", async (string pluginId, PluginManager pluginManager) =>
        {
            var result = await pluginManager.UninstallPluginAsync(pluginId);
            if (!result.Success && result.Message?.Contains("not found", StringComparison.OrdinalIgnoreCase) == true)
            {
                return Results.NotFound(result);
            }
            if (!result.Success)
            {
                return Results.BadRequest(result);
            }
            return Results.Ok(result);
        });

        adminGroup.MapGet("/plugins/{pluginId}/config", (string pluginId, PluginManager pluginManager) =>
        {
            var plugin = pluginManager.GetPlugin(pluginId);
            if (plugin == null)
            {
                return Results.NotFound(new { message = $"Plugin '{pluginId}' not found." });
            }

            var configJson = pluginManager.GetPluginConfigJson(pluginId);
            return Results.Content(string.IsNullOrWhiteSpace(configJson) ? "{}" : configJson, "application/json");
        });

        adminGroup.MapPut("/plugins/{pluginId}/config", async (string pluginId, HttpRequest request, PluginManager pluginManager) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync();
            if (string.IsNullOrWhiteSpace(body))
            {
                body = "{}";
            }

            var (success, errorMessage, statusCode) = await pluginManager.UpdatePluginConfigAsync(pluginId, body);
            if (!success)
            {
                return Results.Json(new { message = errorMessage }, statusCode: statusCode);
            }

            return Results.Ok(new { success = true });
        });

        adminGroup.MapPost("/plugins/import", async (HttpRequest request, PluginManager pluginManager) =>
        {
            try
            {
                Stream stream;
                if (request.HasFormContentType)
                {
                    var form = await request.ReadFormAsync();
                    var file = form.Files.FirstOrDefault();
                    if (file == null)
                    {
                        return Results.BadRequest(new { message = "No file provided in form data." });
                    }
                    stream = file.OpenReadStream();
                }
                else
                {
                    stream = request.Body;
                }

                var result = await pluginManager.ImportPluginPackageAsync(stream);
                return Results.Ok(result);
            }
            catch (InvalidDataException ex)
            {
                return Results.BadRequest(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.Json(new { message = ex.Message }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        // System Settings
        var systemGroup = adminGroup.MapGroup("/system");

        systemGroup.MapGet("/startup", (IStartupRegistrationService startupService) =>
        {
            var status = startupService.GetStatus();
            return Results.Ok(status);
        });

        systemGroup.MapPost("/startup", (StartupUpdateRequest req, IStartupRegistrationService startupService) =>
        {
            var status = startupService.SetStartup(req.Enabled);
            return Results.Ok(status);
        });

        systemGroup.MapGet("/firewall", async (IFirewallRuleService firewallService, [FromQuery] int? port, CancellationToken ct) =>
        {
            var status = await firewallService.GetStatusAsync(port, ct);
            return Results.Ok(status);
        });

        systemGroup.MapPost("/firewall", async (FirewallConfigureRequest req, IFirewallRuleService firewallService, CancellationToken ct) =>
        {
            var result = await firewallService.ConfigureRulesAsync(req ?? new FirewallConfigureRequest(), ct);
            return Results.Ok(result);
        });

        systemGroup.MapPost("/restart", async (HttpRequest request, IHostRestartCoordinator coordinator) =>
        {
            HostRestartRequest? req = null;
            if (request.ContentLength > 0 && request.HasJsonContentType())
            {
                try
                {
                    req = await request.ReadFromJsonAsync<HostRestartRequest>();
                }
                catch
                {
                    // Ignore malformed JSON and proceed with default reason
                }
            }

            var reason = !string.IsNullOrWhiteSpace(req?.Reason) ? req.Reason : "Manual restart via admin API";
            var delay = req?.DelayMs.HasValue == true ? TimeSpan.FromMilliseconds(req.DelayMs.Value) : (TimeSpan?)null;

            coordinator.ScheduleRestart(reason, delay);

            return Results.Ok(new HostRestartResponse
            {
                Scheduled = coordinator.IsRestartScheduled,
                Reason = reason,
                RestartCount = coordinator.RestartCount
            });
        });

        systemGroup.MapGet("/restart", (IHostRestartCoordinator coordinator) =>
        {
            return Results.Ok(new HostRestartStatusResponse
            {
                IsRestartScheduled = coordinator.IsRestartScheduled,
                LastRestartReason = coordinator.LastRestartReason,
                RestartCount = coordinator.RestartCount
            });
        });

        systemGroup.MapGet("/settings", (HttpContext context, IOptions<MdnsOptions> mdnsOptions, IOptions<PluginOptions> pluginOptions, IServer? server) =>
        {
            var currentPort = ResolveCurrentPort(server, context, mdnsOptions);
            var currentHost = "0.0.0.0";
            var (cfgHost, cfgPort) = ReadConfiguredHostAndPort(pluginOptions?.Value);

            return Results.Ok(new SystemSettingsDto
            {
                Host = currentHost,
                Port = currentPort,
                ConfiguredHost = cfgHost ?? currentHost,
                ConfiguredPort = cfgPort ?? currentPort,
                DataDirectory = HostStoragePaths.ResolveDataDirectory(pluginOptions?.Value),
                LogFilePath = HostStoragePaths.ResolveHostLogFilePath(pluginOptions?.Value),
                IsPortable = HostStoragePaths.IsPortableMode(),
                RequiresRestart = (cfgPort.HasValue && cfgPort.Value != currentPort) ||
                                  (cfgHost != null && !string.Equals(cfgHost, currentHost, StringComparison.OrdinalIgnoreCase))
            });
        });

        systemGroup.MapPut("/settings", (UpdateSystemSettingsRequest req, HttpContext context, IOptions<MdnsOptions> mdnsOptions, IOptions<PluginOptions> pluginOptions, IServer? server) =>
        {
            if (req == null || !req.Port.HasValue || req.Port.Value is < 1 or > 65535)
            {
                return Results.BadRequest(new { message = "Invalid port. Port must be between 1 and 65535." });
            }

            var currentPort = ResolveCurrentPort(server, context, mdnsOptions);
            var currentHost = "0.0.0.0";
            var targetHost = !string.IsNullOrWhiteSpace(req.Host) ? req.Host.Trim() : currentHost;
            var targetPort = req.Port.Value;

            var configFilePath = HostStoragePaths.ResolveHostConfigFilePath(pluginOptions?.Value);
            var json = JsonSerializer.Serialize(new { host = targetHost, port = targetPort }, new JsonSerializerOptions { WriteIndented = true });
            AtomicFileWriter.WriteAllText(configFilePath, json);

            var requiresRestart = targetPort != currentPort || !string.Equals(targetHost, currentHost, StringComparison.OrdinalIgnoreCase);

            return Results.Ok(new UpdateSystemSettingsResponse
            {
                Success = true,
                RequiresRestart = requiresRestart,
                ConfiguredHost = targetHost,
                ConfiguredPort = targetPort
            });
        });

        systemGroup.MapGet("/logs", ([FromQuery] int? lines, IOptions<PluginOptions> pluginOptions) =>
        {
            var count = lines is >= 1 and <= 2000 ? lines.Value : 200;
            var logFilePath = HostStoragePaths.ResolveHostLogFilePath(pluginOptions?.Value);
            var tail = FileLoggerProvider.ReadTailLines(logFilePath, count);
            return Results.Ok(new SystemLogsResponse
            {
                Lines = tail,
                TotalCount = tail.Count
            });
        });

        endpoints.MapGet("/api/system/settings", (HttpContext context, IOptions<MdnsOptions> mdnsOptions, IOptions<PluginOptions> pluginOptions, IServer? server) =>
        {
            var currentPort = ResolveCurrentPort(server, context, mdnsOptions);
            var currentHost = "0.0.0.0";
            var (cfgHost, cfgPort) = ReadConfiguredHostAndPort(pluginOptions?.Value);
            var pluginsDir = HostStoragePaths.ResolvePluginsDirectory(pluginOptions?.Value);
            Directory.CreateDirectory(pluginsDir);

            return Results.Ok(new SystemSettingsDto
            {
                Host = currentHost,
                Port = currentPort,
                ConfiguredHost = cfgHost ?? currentHost,
                ConfiguredPort = cfgPort ?? currentPort,
                DataDirectory = HostStoragePaths.ResolveDataDirectory(pluginOptions?.Value),
                PluginsDirectory = pluginsDir,
                LogFilePath = HostStoragePaths.ResolveHostLogFilePath(pluginOptions?.Value),
                IsPortable = HostStoragePaths.IsPortableMode(),
                RequiresRestart = (cfgPort.HasValue && cfgPort.Value != currentPort) ||
                                  (cfgHost != null && !string.Equals(cfgHost, currentHost, StringComparison.OrdinalIgnoreCase))
            });
        });

        endpoints.MapPut("/api/system/settings", (UpdateSystemSettingsRequest req, HttpContext context, IOptions<MdnsOptions> mdnsOptions, IOptions<PluginOptions> pluginOptions, IServer? server) =>
        {
            if (req == null || !req.Port.HasValue || req.Port.Value is < 1 or > 65535)
            {
                return Results.BadRequest(new { message = "Invalid port. Port must be between 1 and 65535." });
            }

            var currentPort = ResolveCurrentPort(server, context, mdnsOptions);
            var currentHost = "0.0.0.0";
            var targetHost = !string.IsNullOrWhiteSpace(req.Host) ? req.Host.Trim() : currentHost;
            var targetPort = req.Port.Value;

            var configFilePath = HostStoragePaths.ResolveHostConfigFilePath(pluginOptions?.Value);
            var json = JsonSerializer.Serialize(new { host = targetHost, port = targetPort }, new JsonSerializerOptions { WriteIndented = true });
            AtomicFileWriter.WriteAllText(configFilePath, json);

            var requiresRestart = targetPort != currentPort || !string.Equals(targetHost, currentHost, StringComparison.OrdinalIgnoreCase);

            return Results.Ok(new UpdateSystemSettingsResponse
            {
                Success = true,
                RequiresRestart = requiresRestart,
                ConfiguredHost = targetHost,
                ConfiguredPort = targetPort
            });
        });

        endpoints.MapGet("/api/system/logs", ([FromQuery] int? lines, IOptions<PluginOptions> pluginOptions) =>
        {
            var count = lines is >= 1 and <= 2000 ? lines.Value : 200;
            var logFilePath = HostStoragePaths.ResolveHostLogFilePath(pluginOptions?.Value);
            var tail = FileLoggerProvider.ReadTailLines(logFilePath, count);
            return Results.Ok(new SystemLogsResponse
            {
                Lines = tail,
                TotalCount = tail.Count
            });
        });

        return endpoints;
    }

    private static bool TryParsePort(string? address, out int port)
    {
        port = 0;
        if (string.IsNullOrWhiteSpace(address)) return false;

        var schemaEnd = address.IndexOf("://", StringComparison.Ordinal);
        var afterSchema = schemaEnd >= 0 ? address.Substring(schemaEnd + 3) : address;
        var slashIndex = afterSchema.IndexOf('/');
        var hostAndPort = slashIndex >= 0 ? afterSchema.Substring(0, slashIndex) : afterSchema;

        var lastColon = hostAndPort.LastIndexOf(':');
        var lastBracket = hostAndPort.LastIndexOf(']');
        if (lastColon > lastBracket && int.TryParse(hostAndPort.Substring(lastColon + 1), out var parsed) && parsed > 0)
        {
            port = parsed;
            return true;
        }

        var normalized = address.Replace("://+", "://localhost").Replace("://*", "://localhost");
        if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Port > 0 && !uri.IsDefaultPort)
        {
            port = uri.Port;
            return true;
        }

        return false;
    }

    private static int ResolveCurrentPort(IServer? server, HttpContext context, IOptions<MdnsOptions> mdnsOptions)
    {
        var addressesFeature = server?.Features.Get<IServerAddressesFeature>()
            ?? context.Features.Get<IServerAddressesFeature>();

        if (addressesFeature != null && addressesFeature.Addresses.Count > 0)
        {
            foreach (var address in addressesFeature.Addresses)
            {
                if (TryParsePort(address, out var port))
                {
                    return port;
                }
            }
        }

        return mdnsOptions.Value?.Port > 0 ? mdnsOptions.Value.Port : 8080;
    }

    private static (string? Host, int? Port) ReadConfiguredHostAndPort(PluginOptions? pluginOptions = null)
    {
        var cfgFile = HostStoragePaths.ResolveHostConfigFilePath(pluginOptions);
        if (!File.Exists(cfgFile)) return (null, null);

        try
        {
            var text = File.ReadAllText(cfgFile);
            using var doc = JsonDocument.Parse(text);
            string? h = null;
            int? p = null;
            if (doc.RootElement.TryGetProperty("host", out var hProp)) h = hProp.GetString();
            if (doc.RootElement.TryGetProperty("port", out var pProp) && pProp.TryGetInt32(out var pVal)) p = pVal;
            return (h, p);
        }
        catch
        {
            return (null, null);
        }
    }
}
