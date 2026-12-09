using System.Buffers;
using System.Net.WebSockets;
using System.Text.Json;
using DexPanel.Agent.Configuration;
using DexPanel.Agent.Media;
using DexPanel.Agent.Security;
using DexPanel.Agent.Telemetry;
using DexPanel.Contracts;

namespace DexPanel.Agent.WebSockets;

/// <summary>
/// Handles WS /ws. Flow: same-origin check → accept → first message must be "auth" within
/// <see cref="AuthTimeout"/> → register session (replacing any older one from the same clientId)
/// → "hello" → receive loop (pong, media commands, volume, subscribe) until close.
/// </summary>
public sealed class WebSocketEndpoint(
    ConnectionManager connections,
    TokenValidator tokens,
    AuthAttemptLimiter limiter,
    AgentOptions options,
    AgentRuntime runtime,
    TelemetryState telemetry,
    MediaHub media,
    DexPanel.Agent.Hardware.HardwareReportService hardware,
    DexPanel.Agent.Hardware.GameTracker games,
    ILogger<WebSocketEndpoint> logger)
{
    private static readonly TimeSpan AuthTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AuthFailureDelay = TimeSpan.FromSeconds(1);

    public async Task HandleAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (!IsSameOrigin(context.Request))
        {
            Log.CrossOriginRejected(logger, context.Connection.RemoteIpAddress?.ToString() ?? "unknown", context.Request.Headers.Origin.ToString());
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (!connections.TryBeginPending())
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        var remote = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var buffer = ArrayPool<byte>.Shared.Rent(Protocol.MaxClientMessageBytes);
        ClientSession? session = null;
        Task? sendLoop = null;

        try
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync(
                new WebSocketAcceptContext { KeepAliveInterval = TimeSpan.Zero }).ConfigureAwait(false);
            var aborted = context.RequestAborted;

            // ── 1. Authenticate ──
            AuthClientMessage? auth;
            using (var authCts = CancellationTokenSource.CreateLinkedTokenSource(aborted))
            {
                authCts.CancelAfter(AuthTimeout);
                var (result, closed) = await ReceiveMessageAsync(socket, buffer, authCts.Token).ConfigureAwait(false);
                if (closed) return;

                if (result is null)
                {
                    await RejectAsync(socket, Protocol.ErrorCodes.AuthTimeout, "Authentication timed out.", aborted).ConfigureAwait(false);
                    return;
                }

                if (!result.Value.Ok)
                {
                    await RejectAsync(socket, result.Value.ErrorCode!, result.Value.Error!, aborted).ConfigureAwait(false);
                    return;
                }

                auth = result.Value.Message as AuthClientMessage;
                if (auth is null)
                {
                    await RejectAsync(socket, Protocol.ErrorCodes.AuthRequired, "First message must be 'auth'.", aborted).ConfigureAwait(false);
                    return;
                }

                var address = context.Connection.RemoteIpAddress;
                if (limiter.IsLimited(address, out var retryAfter))
                {
                    // Refused without looking at the token, so guesses during a lockout tell nothing.
                    await RejectAsync(socket, Protocol.ErrorCodes.RateLimited,
                        $"Too many wrong pairing codes. Try again in {Math.Ceiling(retryAfter.TotalMinutes):0} min.", aborted).ConfigureAwait(false);
                    return;
                }

                if (!tokens.IsValid(auth.Token))
                {
                    limiter.RecordFailure(address);
                    Log.AuthFailed(logger, remote);
                    await Task.Delay(AuthFailureDelay, aborted).ConfigureAwait(false); // slows brute force
                    await RejectAsync(socket, Protocol.ErrorCodes.AuthFailed, "Invalid pairing code.", aborted).ConfigureAwait(false);
                    return;
                }
                limiter.RecordSuccess(address);
            }

            // ── 2. Register ──
            session = new ClientSession(socket, auth.ClientId, remote, logger, aborted);
            if (connections.Register(session) == ConnectionManager.RegisterResult.Full)
            {
                await session.DisposeAsync().ConfigureAwait(false);
                session = null;
                await RejectAsync(socket, Protocol.ErrorCodes.ServerFull, "Maximum number of clients reached.", aborted).ConfigureAwait(false);
                return;
            }
            connections.EndPending();

            Log.ClientConnected(logger, session.ClientId, remote, session.SessionId, connections.Count);

            sendLoop = session.RunSendLoopAsync();
            session.TryEnqueue(JsonSerializer.SerializeToUtf8Bytes(
                HelloMessage.Create(runtime.Version, runtime.Hostname, session.SessionId, options.HeartbeatIntervalSeconds,
                    options.Modules.EnabledNames(), options.ToContract(), telemetry.Environment, telemetry.Sensors),
                ContractsJsonContext.Default.HelloMessage));

            // Show data immediately instead of waiting for the next tick.
            var latest = telemetry.FreshFrame();
            if (!latest.IsEmpty) session.TryEnqueue(latest);
            foreach (var frame in media.Snapshot()) session.TryEnqueue(frame);

            // ── 3. Receive loop ──
            while (true)
            {
                var (result, closed) = await ReceiveMessageAsync(socket, buffer, session.Token).ConfigureAwait(false);
                if (closed || result is null) break; // closed by peer, or session cancelled

                session.MarkReceived();
                if (!result.Value.Ok)
                {
                    Log.InvalidMessage(logger, session.ClientId, result.Value.Error!);
                    session.RequestClose(WebSocketCloseStatus.PolicyViolation, result.Value.ErrorCode!,
                        Error(result.Value.ErrorCode!, result.Value.Error!));
                    continue; // keep reading until the peer acknowledges the close or the grace period ends
                }

                if (result.Value.Message is AuthClientMessage)
                {
                    session.RequestClose(WebSocketCloseStatus.PolicyViolation, Protocol.ErrorCodes.InvalidMessage,
                        Error(Protocol.ErrorCodes.InvalidMessage, "Already authenticated."));
                }
                else if (result.Value.Message is MediaCommandClientMessage cmd)
                {
                    media.HandleCommand(cmd);
                }
                else if (result.Value.Message is VolumeClientMessage vol)
                {
                    media.HandleVolume(vol);
                }
                else if (result.Value.Message is DeckPressClientMessage press)
                {
                    media.HandleDeckPress(press);
                }
                else if (result.Value.Message is NotificationClientMessage note)
                {
                    media.HandleNotification(note);
                }
                else if (result.Value.Message is EndProcessClientMessage end)
                {
                    media.HandleEndProcess(end);
                }
                else if (result.Value.Message is HardwareRequestClientMessage hw)
                {
                    if (hw.ResetGame is { } reset) games.Reset(reset);
                    if (hw.GameTesting is { } testing) games.SetEnabled(testing);
                    _ = SendHardwareAsync(session);
                }
                else if (result.Value.Message is SubscribeClientMessage sub)
                {
                    session.WantsLevels = sub.Levels;
                    media.RefreshLevelsDemand();
                }
                // PongClientMessage: MarkReceived() above is all that is needed.
            }
        }
        catch (WebSocketException ex)
        {
            Log.SocketEnded(logger, remote, ex.Message);
        }
        catch (OperationCanceledException) { }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);

            if (session is not null)
            {
                connections.Unregister(session);
                if (session.WantsLevels) media.RefreshLevelsDemand();
                await session.DisposeAsync().ConfigureAwait(false);
                if (sendLoop is not null) await sendLoop.ConfigureAwait(false);
                Log.ClientDisconnected(logger, session.ClientId, session.SessionId, connections.Count);
            }
            else
            {
                connections.EndPending();
            }
        }
    }

    /// <summary>
    /// Reads one complete text message. Returns (null, false) when cancelled (timeout),
    /// (_, true) when the peer closed the socket.
    /// </summary>
    private static async Task<(ClientMessageParser.Result? Result, bool Closed)> ReceiveMessageAsync(
        WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        var count = 0;
        try
        {
            while (true)
            {
                if (count >= buffer.Length || count >= Protocol.MaxClientMessageBytes)
                {
                    // Drain is not worth it: message too big → protocol violation.
                    return (ClientMessageParser.Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Message too large."), false);
                }

                var segment = new ArraySegment<byte>(buffer, count, Math.Min(buffer.Length, Protocol.MaxClientMessageBytes) - count);
                var r = await socket.ReceiveAsync(segment, ct).ConfigureAwait(false);

                if (r.MessageType == WebSocketMessageType.Close)
                {
                    if (socket.State == WebSocketState.CloseReceived)
                    {
                        try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None).ConfigureAwait(false); }
                        catch (WebSocketException) { }
                    }
                    return (null, true);
                }

                if (r.MessageType == WebSocketMessageType.Binary)
                    return (ClientMessageParser.Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Binary frames are not accepted."), false);

                count += r.Count;
                if (r.EndOfMessage)
                    return (ClientMessageParser.Parse(buffer.AsSpan(0, count)), false);
            }
        }
        catch (OperationCanceledException)
        {
            return (null, socket.State is WebSocketState.Aborted or WebSocketState.Closed);
        }
    }

    private static async Task RejectAsync(WebSocket socket, string code, string message, CancellationToken ct)
    {
        if (socket.State != WebSocketState.Open) return;
        try
        {
            await socket.SendAsync(Error(code, message), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
            using var closeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            closeCts.CancelAfter(TimeSpan.FromSeconds(2));
            await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, code, closeCts.Token).ConfigureAwait(false);
        }
        catch (WebSocketException) { }
        catch (OperationCanceledException) { }
    }

    private static byte[] Error(string code, string message) =>
        JsonSerializer.SerializeToUtf8Bytes(ErrorMessage.Create(code, message), ContractsJsonContext.Default.ErrorMessage);

    /// <summary>
    /// Browsers always send Origin on WebSocket upgrades. It must match the host the page was
    /// served from (the agent serves the dashboard itself). Non-browser clients without Origin are allowed;
    /// they still need the pairing token.
    /// </summary>
    internal static bool IsSameOrigin(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(origin)) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        var originHost = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        return string.Equals(originHost, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The hardware summary, to the phone that asked (built off the receive loop).</summary>
    private async Task SendHardwareAsync(ClientSession session)
    {
        try
        {
            var report = await hardware.GetAsync(session.Token).ConfigureAwait(false);
            session.TryEnqueue(JsonSerializer.SerializeToUtf8Bytes(report, ContractsJsonContext.Default.HardwareReport));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.HardwareReportPart(logger, "the summary", $"{ex.GetType().Name}: {ex.Message}");
        }
    }
}
