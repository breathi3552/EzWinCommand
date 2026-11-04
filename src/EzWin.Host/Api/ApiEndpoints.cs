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

        return endpoints;
    }
}
