using EzWin.Host.Execution;
using EzWin.Host.Plugins;
using EzWin.Host.Resources;
using EzWin.Host.State;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace EzWin.Host.Api;

public static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapEzWinApi(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v3");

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

            context.Response.Headers.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";

            await stateHub.SubscribeAsync(context.Response, since, cancellationToken);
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
                "COMMAND_NOT_FOUND" => Results.NotFound(result),
                "INVALID_ARGUMENTS" => Results.BadRequest(result),
                "TIMEOUT" => Results.Json(result, statusCode: StatusCodes.Status504GatewayTimeout),
                _ => Results.Ok(result)
            };
        });

        var adminGroup = group.MapGroup("/admin");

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

        return endpoints;
    }
}
