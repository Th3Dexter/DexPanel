using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;
using DexPanel.Contracts;

namespace DexPanel.Companion;

/// <summary>
/// Connects to the local agent's pipe (retrying while the agent is not running), streams media and
/// audio state, and executes the commands the agent forwards from phones.
/// Cadence: media + audio every second (only sent when changed, or every 5 s as a refresh);
/// levels ~12× per second, and only while a phone has the Media page open.
/// </summary>
internal sealed class AgentLink(Action<bool> onConnectionChanged, Action<AgentInfo> onAgentInfo, Action<HardwareReport> onHardware) : IDisposable
{
    private static readonly TimeSpan StateInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LevelsInterval = TimeSpan.FromMilliseconds(83);
    private static readonly TimeSpan Refresh = TimeSpan.FromSeconds(5);
    private static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0";

    private readonly MediaSource _media = new();
    private readonly SemaphoreSlim _audioLock = new(1, 1);
    private AudioSource? _audio;
    private readonly DeckSource _deck = new();
    private readonly DeviceSource _devices = new();
    private readonly NotificationSource _notifications = new();
    private readonly CalendarSource _calendar = new();
    private static readonly TimeSpan DevicesInterval = TimeSpan.FromSeconds(20);
    private Channel<PipeEnvelope>? _outbound;

    /// <summary>
    /// A request for the hardware summary (with what to change first: power supply, a game's test,
    /// game testing on/off); the agent answers with a fresh summary. False when not connected.
    /// </summary>
    public bool RequestHardware(PipeEnvelope request) =>
        request.Type == PipeTypes.HardwareRequest && (Volatile.Read(ref _outbound)?.Writer.TryWrite(request) ?? false);

    public async Task RunAsync(CancellationToken ct)
    {
        _audio = new AudioSource();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var pipe = new NamedPipeClientStream(".", MediaProtocol.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                    await pipe.ConnectAsync(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
                    onConnectionChanged(true);
                    CompanionLog.Write("Connected to the agent.");
                    await ServeAsync(pipe, ct).ConfigureAwait(false);
                    CompanionLog.Write("Agent connection ended.");
                }
                catch (TimeoutException) { } // agent not running: keep trying quietly
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    // Whatever happens, never stop trying: running must mean "working".
                    CompanionLog.Write("Agent connection", ex);
                }

                onConnectionChanged(false);
                try { await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
        finally
        {
            _audio.Dispose();
            _audio = null;
        }
    }

    private async Task ServeAsync(NamedPipeClientStream pipe, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var outbound = Channel.CreateBounded<PipeEnvelope>(new BoundedChannelOptions(128) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        var levelsEnabled = false;
        Volatile.Write(ref _outbound, outbound);
        await _audioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _audio!.ResetIcons();
            _deck.ResetIcons();
        }
        finally { _audioLock.Release(); }

        var writer = Task.Run(async () =>
        {
            try
            {
                await foreach (var e in outbound.Reader.ReadAllAsync(cts.Token).ConfigureAwait(false))
                {
                    var bytes = JsonSerializer.SerializeToUtf8Bytes(e, ContractsJsonContext.Default.PipeEnvelope);
                    var line = new byte[bytes.Length + 1];
                    bytes.CopyTo(line, 0);
                    line[^1] = (byte)'\n';
                    await pipe.WriteAsync(line, cts.Token).ConfigureAwait(false); // one write per line
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { CompanionLog.Write("Writing to the agent", ex); }
            finally { await cts.CancelAsync().ConfigureAwait(false); }
        }, CancellationToken.None);

        var stateNow = new SemaphoreSlim(0, 1); // poked after a command so the phone sees the result quickly
        var reader = Task.Run(async () =>
        {
            try
            {
                using var sr = new StreamReader(pipe, leaveOpen: true);
                while (!cts.IsCancellationRequested)
                {
                    var line = await sr.ReadLineAsync(cts.Token).ConfigureAwait(false);
                    if (line is null) break;
                    PipeEnvelope? e;
                    try { e = JsonSerializer.Deserialize(line, ContractsJsonContext.Default.PipeEnvelope); }
                    catch (JsonException) { continue; }
                    if (e is null) continue;

                    if (e.Type == PipeTypes.Agent && e.Agent is { } agent)
                    {
                        onAgentInfo(agent);
                    }
                    else if (e.Type == PipeTypes.Hardware && e.Hardware is { } hw)
                    {
                        onHardware(hw);
                    }
                    else if (e.Type == PipeTypes.Levels && e.LevelsEnabled is { } on)
                    {
                        Volatile.Write(ref levelsEnabled, on);
                    }
                    else if (e.Type == PipeTypes.Command && e.Command is { } c)
                    {
                        try
                        {
                            if (c.Action is MediaProtocol.Actions.DismissNotification or MediaProtocol.Actions.ClearNotifications)
                            {
                                var changed = await Task.Run(() => c.Target is { } id ? _notifications.Dismiss(id) : _notifications.ClearAll(), cts.Token).ConfigureAwait(false);
                                if (changed) outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Notifications, Notifications: _notifications.BuildMessage()));
                            }
                            else if (c.Action == MediaProtocol.Actions.EndProcess && c.Target is { } processName)
                            {
                                var result = await Task.Run(() => ProcessControl.End(processName), cts.Token).ConfigureAwait(false);
                                outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.EndResult, EndResult: result));
                            }
                            else if (c.Action == MediaProtocol.Actions.DeckPress && c.Target is { } button)
                            {
                                if (_deck.Press(button))
                                {
                                    await _audioLock.WaitAsync(cts.Token).ConfigureAwait(false);
                                    try { _audio!.ToggleMic(); }
                                    finally { _audioLock.Release(); }
                                }
                            }
                            else if (c.Action == MediaProtocol.Actions.Volume)
                            {
                                await _audioLock.WaitAsync(cts.Token).ConfigureAwait(false);
                                try { _audio!.Execute(c); }
                                finally { _audioLock.Release(); }
                            }
                            else
                            {
                                await _media.ExecuteAsync(c).ConfigureAwait(false);
                            }
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException) { CompanionLog.Write($"Command {c.Action}", ex); }
                        try { if (stateNow.CurrentCount == 0) stateNow.Release(); }
                        catch (SemaphoreFullException) { }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { CompanionLog.Write("Reading from the agent", ex); }
            finally { await cts.CancelAsync().ConfigureAwait(false); }
        }, CancellationToken.None);

        outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Hello, Version: Version));

        // Bluetooth devices: on their own loop (a scan can take a few seconds), sent when changed.
        var devices = Task.Run(async () =>
        {
            string? last = null;
            var lastSent = DateTime.MinValue;
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var m = await _devices.ReadAsync(cts.Token).ConfigureAwait(false);
                    var json = JsonSerializer.Serialize(m, ContractsJsonContext.Default.DevicesMessage);
                    if (json != last || DateTime.UtcNow - lastSent > TimeSpan.FromMinutes(1))
                    {
                        last = json;
                        lastSent = DateTime.UtcNow;
                        outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Devices, Devices: m));
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { CompanionLog.Write("Reading Bluetooth devices", ex); }
                try { await Task.Delay(DevicesInterval, cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }, CancellationToken.None);

        // Notifications: checked every few seconds; the history and its pictures go out right away.
        foreach (var picture in _notifications.Pictures) outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Image, Image: picture));
        outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Notifications, Notifications: _notifications.BuildMessage()));
        var notifications = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var (changed, pictures) = _notifications.Poll();
                    foreach (var p in pictures) outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Image, Image: p));
                    if (changed) outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Notifications, Notifications: _notifications.BuildMessage()));
                }
                catch (Exception ex) { CompanionLog.Write("Notifications", ex); }
                try { await Task.Delay(TimeSpan.FromSeconds(3), cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }, CancellationToken.None);

        // A full-screen app in front (a game, most likely): checked every 2 s, sent when it changes.
        // The agent measures what limits it while it is played.
        var games = Task.Run(async () =>
        {
            // Reported once it has stayed in front for 10 s, so a screenshot tool or an overlay that
            // briefly covers a game is never taken for one; "nothing in front" is reported at once.
            const int StableChecks = 5;
            var last = "";
            var candidate = "";
            var seen = 0;
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var app = GameWatch.Current();
                    var key = app is null ? "" : $"{app.Id}|{app.Name}|{app.Pid}|{app.RefreshHz}";
                    seen = key == candidate ? seen + 1 : 1;
                    candidate = key;
                    if (key != last && (app is null || seen >= StableChecks))
                    {
                        last = key;
                        outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Foreground, Foreground: app));
                    }
                }
                catch (Exception ex) { CompanionLog.Write("Game detection", ex); }
                try { await Task.Delay(TimeSpan.FromSeconds(2), cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }, CancellationToken.None);

        // Apps that don't respond: checked every 2 s, sent when the list changes.
        var hung = Task.Run(async () =>
        {
            var last = "";
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var m = ProcessControl.Hung();
                    var key = string.Join('|', m.Apps.Select(a => a.Name));
                    if (key != last)
                    {
                        last = key;
                        outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Hung, Hung: m));
                    }
                }
                catch (Exception ex) { CompanionLog.Write("Checking for apps that don't respond", ex); }
                try { await Task.Delay(TimeSpan.FromSeconds(2), cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }, CancellationToken.None);

        // Calendar: the links are downloaded every 15 minutes (or when the list changes).
        outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Calendar, Calendar: _calendar.Message));
        var calendar = Task.Run(async () =>
        {
            var day = DateTime.Today;
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    if (DateTime.Today != day)
                    {
                        day = DateTime.Today;
                        _calendar.Invalidate(); // a new day (or month): move the window
                    }
                    if (await _calendar.RefreshAsync(cts.Token).ConfigureAwait(false))
                        outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Calendar, Calendar: _calendar.Message));
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { CompanionLog.Write("Calendar", ex); }
                try { await Task.Delay(TimeSpan.FromSeconds(5), cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }, CancellationToken.None);

        string? lastMedia = null, lastAudio = null, lastDeck = null;
        var lastDeckSent = DateTime.MinValue;
        var lastMediaSent = DateTime.MinValue;
        var lastAudioSent = DateTime.MinValue;
        var nextState = DateTime.MinValue;

        try
        {
            while (!cts.IsCancellationRequested)
            {
                var now = DateTime.UtcNow;
                if (now >= nextState)
                {
                    nextState = now + StateInterval;

                    // Media
                    try
                    {
                        var m = await _media.ReadAsync().ConfigureAwait(false);
                        if (m.NewArt is { } art) outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Image, Image: art));
                        var json = JsonSerializer.Serialize(m.Message with { PositionMs = null }, ContractsJsonContext.Default.MediaMessage);
                        // Position moves every second while playing; send each second then, otherwise on change.
                        if (json != lastMedia || m.Message.Status == MediaProtocol.Status.Playing || now - lastMediaSent > Refresh)
                        {
                            lastMedia = json;
                            lastMediaSent = now;
                            outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Media, Media: m.Message));
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { CompanionLog.Write("Reading media", ex); }

                    // Audio
                    await _audioLock.WaitAsync(cts.Token).ConfigureAwait(false);
                    try
                    {
                        var a = _audio!.Read();
                        foreach (var icon in a.NewIcons) outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Image, Image: icon));
                        var json = JsonSerializer.Serialize(a.Message, ContractsJsonContext.Default.AudioMessage);
                        if (json != lastAudio || now - lastAudioSent > Refresh || a.NewIcons.Count > 0)
                        {
                            lastAudio = json;
                            lastAudioSent = now;
                            outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Audio, Audio: a.Message));
                        }

                        // Deck (needs the microphone state for its mute button)
                        var d = _deck.Read(_audio.MicMuted());
                        foreach (var image in d.NewImages) outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Image, Image: image));
                        var deckJson = JsonSerializer.Serialize(d.Message, ContractsJsonContext.Default.DeckMessage);
                        if (deckJson != lastDeck || now - lastDeckSent > Refresh)
                        {
                            lastDeck = deckJson;
                            lastDeckSent = now;
                            outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Deck, Deck: d.Message));
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { CompanionLog.Write("Reading audio", ex); }
                    finally { _audioLock.Release(); }
                }

                if (Volatile.Read(ref levelsEnabled))
                {
                    await _audioLock.WaitAsync(cts.Token).ConfigureAwait(false);
                    try { outbound.Writer.TryWrite(new PipeEnvelope(PipeTypes.Levels, Levels: _audio!.ReadLevels())); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { CompanionLog.Write("Reading levels", ex); }
                    finally { _audioLock.Release(); }
                    await Wait(stateNow, LevelsInterval, cts.Token).ConfigureAwait(false);
                }
                else
                {
                    var until = nextState - DateTime.UtcNow;
                    if (await Wait(stateNow, until > TimeSpan.Zero ? until : TimeSpan.Zero, cts.Token).ConfigureAwait(false))
                        nextState = DateTime.UtcNow.AddMilliseconds(150); // after a command: refresh shortly
                }
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            await cts.CancelAsync().ConfigureAwait(false);
            Volatile.Write(ref _outbound, null);
            outbound.Writer.TryComplete();
            await Task.WhenAll(writer, reader, devices, notifications, calendar, hung, games).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        _deck.Dispose();
        _devices.Dispose();
        _calendar.Dispose();
        _audioLock.Dispose();
        _audio?.Dispose();
        _audio = null;
    }

    /// <summary>Waits for <paramref name="delay"/> or until poked; true when poked.</summary>
    private static async Task<bool> Wait(SemaphoreSlim poke, TimeSpan delay, CancellationToken ct)
    {
        try { return await poke.WaitAsync(delay, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }
    }
}
