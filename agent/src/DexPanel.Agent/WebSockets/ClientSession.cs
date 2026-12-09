using System.Net.WebSockets;
using System.Threading.Channels;

namespace DexPanel.Agent.WebSockets;

/// <summary>
/// One authenticated WebSocket client. Outbound messages go through a small bounded queue that
/// drops the oldest frame when full, so a slow or stalled phone can never grow memory or block
/// the telemetry pipeline. All sends happen on a single send loop (WebSocket allows one sender).
/// </summary>
public sealed class ClientSession : IAsyncDisposable
{
    private const int OutboundCapacity = 16;
    private static readonly TimeSpan CloseGracePeriod = TimeSpan.FromSeconds(3);

    private readonly WebSocket _socket;
    private readonly Channel<ReadOnlyMemory<byte>> _outbound;
    private readonly CancellationTokenSource _cts;
    private readonly ILogger _logger;
    private long _lastReceivedTicks;
    private CloseRequest? _closeRequest;

    private sealed record CloseRequest(WebSocketCloseStatus Status, string Reason, ReadOnlyMemory<byte> FinalMessage);

    public ClientSession(WebSocket socket, string clientId, string remoteAddress, ILogger logger, CancellationToken aborted)
    {
        _socket = socket;
        _logger = logger;
        ClientId = clientId;
        RemoteAddress = remoteAddress;
        SessionId = Guid.NewGuid().ToString("N")[..12];
        ConnectedAt = DateTimeOffset.UtcNow;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        _outbound = Channel.CreateBounded<ReadOnlyMemory<byte>>(new BoundedChannelOptions(OutboundCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        MarkReceived();
    }

    public string SessionId { get; }
    public string ClientId { get; }
    public string RemoteAddress { get; }
    public DateTimeOffset ConnectedAt { get; }
    public CancellationToken Token => _cts.Token;

    /// <summary>The phone has the Media page open and wants live audio levels.</summary>
    public bool WantsLevels
    {
        get => Volatile.Read(ref _wantsLevels);
        set => Volatile.Write(ref _wantsLevels, value);
    }
    private bool _wantsLevels;

    public long MillisecondsSinceLastReceive => Environment.TickCount64 - Interlocked.Read(ref _lastReceivedTicks);

    public void MarkReceived() => Interlocked.Exchange(ref _lastReceivedTicks, Environment.TickCount64);

    /// <summary>Queues a pre-serialized UTF-8 JSON frame. Never blocks.</summary>
    public bool TryEnqueue(ReadOnlyMemory<byte> utf8Json) => _outbound.Writer.TryWrite(utf8Json);

    /// <summary>
    /// Asks the send loop to flush, send an optional final error message and close the socket.
    /// If the peer does not complete the close handshake in time, the connection is aborted.
    /// </summary>
    public void RequestClose(WebSocketCloseStatus status, string reason, ReadOnlyMemory<byte> finalMessage = default)
    {
        if (Interlocked.CompareExchange(ref _closeRequest, new CloseRequest(status, reason, finalMessage), null) is not null)
            return;
        _outbound.Writer.TryComplete();
        try { _cts.CancelAfter(CloseGracePeriod); }
        catch (ObjectDisposedException) { }
    }

    public async Task RunSendLoopAsync()
    {
        try
        {
            await foreach (var frame in _outbound.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                await _socket.SendAsync(frame, WebSocketMessageType.Text, endOfMessage: true, _cts.Token).ConfigureAwait(false);
            }

            var req = Volatile.Read(ref _closeRequest);
            if (req is not null && _socket.State == WebSocketState.Open)
            {
                if (!req.FinalMessage.IsEmpty)
                    await _socket.SendAsync(req.FinalMessage, WebSocketMessageType.Text, true, _cts.Token).ConfigureAwait(false);
                await _socket.CloseOutputAsync(req.Status, req.Reason, _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex)
        {
            Log.SocketEnded(_logger, RemoteAddress, ex.Message);
        }
        catch (ObjectDisposedException) { }
    }

    public ValueTask DisposeAsync()
    {
        _outbound.Writer.TryComplete();
        _cts.Cancel();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }
}
