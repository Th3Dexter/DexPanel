using System.Runtime.InteropServices;
using DexPanel.Agent.Configuration;
using DexPanel.Agent.Security;
using DexPanel.Agent.Telemetry;
using DexPanel.Agent.WebSockets;
using DexPanel.Contracts;

namespace DexPanel.Agent.Endpoints;

public static class ApiEndpoints
{
    public static void MapDexPanelApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // Unauthenticated liveness probe: deliberately reveals nothing about the machine.
        api.MapGet("/health", (AgentRuntime runtime) =>
            TypedResults.Json(
                new HealthResponse("ok", Protocol.SchemaVersion, runtime.Version, runtime.UptimeSeconds),
                ContractsJsonContext.Default.HealthResponse));

        api.MapGet("/info", (HttpContext http, TokenValidator tokens, AuthAttemptLimiter limiter, AgentRuntime runtime, AgentOptions options, ConnectionManager connections, TelemetryState telemetry) =>
        {
            if (Authorize(http, tokens, limiter) is { } denied) return denied;

            return TypedResults.Json(
                new InfoResponse(
                    Protocol.SchemaVersion,
                    runtime.Version,
                    runtime.Hostname,
                    RuntimeInformation.OSDescription,
                    Environment.ProcessorCount,
                    AgentRuntime.SystemUptimeSeconds,
                    runtime.StartedAt,
                    options.Modules.EnabledNames(),
                    options.ToContract(),
                    options.HeartbeatIntervalSeconds,
                    connections.Count,
                    telemetry.Environment,
                    telemetry.Sensors),
                ContractsJsonContext.Default.InfoResponse);
        });

        // Cover art and app icons for the Media page (bytes come from DexPanel Companion).
        api.MapGet("/media/art/{id}", (string id, HttpContext http, TokenValidator tokens, AuthAttemptLimiter limiter, DexPanel.Agent.Media.MediaHub media) =>
            Authorize(http, tokens, limiter) ?? ImageResult(http, media.GetArt(id)));
        api.MapGet("/media/icon/{id}", (string id, HttpContext http, TokenValidator tokens, AuthAttemptLimiter limiter, DexPanel.Agent.Media.MediaHub media) =>
            Authorize(http, tokens, limiter) ?? ImageResult(http, media.GetIcon(id)));

        // Optional dashboard defaults (dashboard.json). 204 = none configured, phone uses built-ins.
        api.MapGet("/dashboard-config", (HttpContext http, TokenValidator tokens, AuthAttemptLimiter limiter, DashboardConfigFile file, ILogger<DashboardConfigFile> log) =>
        {
            if (Authorize(http, tokens, limiter) is { } denied) return denied;

            var (status, json, error) = file.Read();
            switch (status)
            {
                case DashboardConfigFile.Status.Ok:
                    return Results.Bytes(json!, "application/json");
                case DashboardConfigFile.Status.Invalid:
                    Log.DashboardConfigInvalid(log, file.Path, error ?? "invalid");
                    return Results.Problem($"dashboard.json is invalid: {error}", statusCode: StatusCodes.Status422UnprocessableEntity);
                default:
                    return Results.NoContent();
            }
        });

        // Unknown API routes must 404, not fall through to the SPA's index.html.
        api.MapFallback(() => Results.NotFound());

        app.Map("/ws", (HttpContext http, WebSocketEndpoint endpoint) => endpoint.HandleAsync(http));
    }

    private static IResult ImageResult(HttpContext http, DexPanel.Agent.Media.MediaHub.Image? image)
    {
        if (image is null) return Results.NotFound();
        // Ids are content hashes / app ids: the phone may cache them; private = never in shared caches.
        http.Response.Headers.CacheControl = "private, max-age=86400";
        return Results.Bytes(image.Bytes, image.Mime);
    }

    /// <summary>Bearer check with brute-force limiting. Null = authorized; otherwise the response to send.</summary>
    private static IResult? Authorize(HttpContext http, TokenValidator tokens, AuthAttemptLimiter limiter)
    {
        var remote = http.Connection.RemoteIpAddress;
        if (limiter.IsLimited(remote, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var header = http.Request.Headers.Authorization.ToString();
        if (tokens.IsValidBearer(header))
        {
            limiter.RecordSuccess(remote);
            return null;
        }

        if (header.Length > 0) limiter.RecordFailure(remote); // only actual guesses count
        http.Response.Headers.WWWAuthenticate = "Bearer";
        return Results.Unauthorized();
    }
}
