using System.Buffers;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Threading.Channels;
using DexPanel.Agent.WebSockets;
using DexPanel.Contracts;

namespace DexPanel.Agent.Media;

/// <summary>
/// Bridge between DexPanel Companion (user session; media + audio) and the phones.
///
/// The agent serves a local named pipe; the companion connects to it. Everything the companion
/// sends is validated and re-serialized here (the pipe is a trust boundary too), cached, and
/// broadcast to phones. Phone commands go the other way. Live audio levels are produced only
/// while at least one phone has the Media page open (subscribe), so they cost nothing otherwise.
/// </summary>
public sealed class MediaHub(ConnectionManager connections, AgentInfo agentInfo, DexPanel.Agent.Hardware.HardwareReportService hardware,
    DexPanel.Agent.Hardware.GameTracker games, ILogger<MediaHub> logger) : BackgroundService
{
    private const int MaxApps = 32;
    private const int MaxText = 300;
    private const int MaxArtBytes = 2 * 1024 * 1024;
    private const int MaxIconBytes = 128 * 1024;
    private const int MaxIcons = 128;
    private const int MaxArts = 4;

    private readonly Lock _gate = new();
    private Channel<byte[]>? _toCompanion;
    private string? _companionVersion;
    private byte[]? _media;
    private byte[]? _audio;
    private byte[]? _deck;
    private byte[]? _devices;
    private byte[]? _notifications;
    private byte[]? _calendar;
    private byte[]? _hung;
    private const int MaxNotifications = 60;
    private const int MaxEvents = 600;
    private const int MaxNotificationPictures = 40;
    private readonly Queue<string> _notificationPictures = new();
    private const int MaxDevices = 24;
    private const int MaxDeckButtons = 10; // 2 rows of 5 on the phone
    private readonly Dictionary<string, Image> _icons = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Id, Image Image)> _arts = new();
    private bool _levelsEnabled;

    public sealed record Image(string Mime, byte[] Bytes);

    /// <summary>Tests use their own name so they never collide with an installed agent.</summary>
    internal string PipeName { get; init; } = MediaProtocol.PipeName;

    public bool CompanionConnected
    {
        get { lock (_gate) return _toCompanion is not null; }
    }

    // ─────────────────────────────────────────── phone side

    /// <summary>State a newly connected phone needs right away.</summary>
    public IReadOnlyList<byte[]> Snapshot()
    {
        lock (_gate)
        {
            var list = new List<byte[]>(4) { Serialize(HelperMessage.Create(_toCompanion is not null, _companionVersion)) };
            if (_toCompanion is null) return list;
            if (_media is not null) list.Add(_media);
            if (_audio is not null) list.Add(_audio);
            if (_deck is not null) list.Add(_deck);
            if (_devices is not null) list.Add(_devices);
            if (_notifications is not null) list.Add(_notifications);
            if (_calendar is not null) list.Add(_calendar);
            if (_hung is not null) list.Add(_hung);
            return list;
        }
    }

    public Image? GetArt(string id)
    {
        lock (_gate)
        {
            foreach (var (artId, image) in _arts)
                if (artId == id) return image;
            return null;
        }
    }

    public Image? GetIcon(string id)
    {
        lock (_gate) return _icons.GetValueOrDefault(id);
    }

    public void HandleCommand(MediaCommandClientMessage m) =>
        Send(new PipeEnvelope(PipeTypes.Command, Command: new PipeCommand(m.Action, PositionMs: m.PositionMs, Shuffle: m.Shuffle, Repeat: m.Repeat)));

    public void HandleVolume(VolumeClientMessage m) =>
        Send(new PipeEnvelope(PipeTypes.Command, Command: new PipeCommand(MediaProtocol.Actions.Volume, m.Target, Volume: m.Volume, Muted: m.Muted)));

    public void HandleDeckPress(DeckPressClientMessage m) =>
        Send(new PipeEnvelope(PipeTypes.Command, Command: new PipeCommand(MediaProtocol.Actions.DeckPress, m.Button)));

    /// <summary>Dismiss one notification, or all of them (the companion keeps the list).</summary>
    public void HandleNotification(NotificationClientMessage m) =>
        Send(new PipeEnvelope(PipeTypes.Command, Command: new PipeCommand(
            m.Id is null ? MediaProtocol.Actions.ClearNotifications : MediaProtocol.Actions.DismissNotification, m.Id)));

    /// <summary>The phone asked to end an app; the companion (running as the user) decides and does it.</summary>
    public void HandleEndProcess(EndProcessClientMessage m)
    {
        if (!Send(new PipeEnvelope(PipeTypes.Command, Command: new PipeCommand(MediaProtocol.Actions.EndProcess, m.Name))))
            connections.Broadcast(JsonSerializer.SerializeToUtf8Bytes(
                new EndProcessResultMessage(Protocol.SchemaVersion, MediaProtocol.EndProcessResult, m.Name, 0, "The DexPanel app isn't running on the PC."),
                ContractsJsonContext.Default.EndProcessResultMessage));
    }

    /// <summary>Call after a phone subscribes/unsubscribes or disconnects.</summary>
    public void RefreshLevelsDemand()
    {
        var wanted = connections.Sessions.Any(s => s.WantsLevels);
        bool changed;
        lock (_gate)
        {
            changed = wanted != _levelsEnabled;
            _levelsEnabled = wanted;
        }
        if (changed) Send(new PipeEnvelope(PipeTypes.Levels, LevelsEnabled: wanted));
    }

    /// <summary>Queues a message for the companion; false when it isn't connected.</summary>
    private bool Send(PipeEnvelope e)
    {
        Channel<byte[]>? ch;
        lock (_gate) ch = _toCompanion;
        return ch is not null && ch.Writer.TryWrite(JsonSerializer.SerializeToUtf8Bytes(e, ContractsJsonContext.Default.PipeEnvelope));
    }

    // ─────────────────────────────────────────── companion side

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = CreatePipe();
                await pipe.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
                await ServeAsync(pipe, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // Never let a companion problem stop the agent: log, wait, serve again.
                Log.CompanionError(logger, $"{ex.GetType().Name}: {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ConfigureAwait(false);
            }
            finally
            {
                if (pipe is not null) await pipe.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private const int PipeBufferSize = 64 * 1024;

    /// <summary>One write per line (JSON + newline), so a line never arrives split by our own writes.</summary>
    internal static byte[] WithNewline(byte[] json)
    {
        var b = new byte[json.Length + 1];
        json.CopyTo(b, 0);
        b[^1] = (byte)'\n';
        return b;
    }

    private NamedPipeServerStream CreatePipe()
    {
        const PipeOptions opts = PipeOptions.Asynchronous;
        if (!OperatingSystem.IsWindows())
            return new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, opts, PipeBufferSize, PipeBufferSize);

        // SYSTEM (the agent) full control; the interactive (signed-in) user may connect.
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, opts, PipeBufferSize, PipeBufferSize, security);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var outbound = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        lock (_gate)
        {
            _toCompanion = outbound;
            _companionVersion = null;
        }
        Log.CompanionConnected(logger);
        connections.Broadcast(Serialize(HelperMessage.Create(true, null)));
        // Pairing details for the DexPanel window.
        Send(new PipeEnvelope(PipeTypes.Agent, Agent: agentInfo));

        // Tell the new companion right away whether any phone wants live levels.
        var wanted = connections.Sessions.Any(s => s.WantsLevels);
        lock (_gate) _levelsEnabled = wanted;
        Send(new PipeEnvelope(PipeTypes.Levels, LevelsEnabled: wanted));

        var writer = Task.Run(async () =>
        {
            try
            {
                await foreach (var line in outbound.Reader.ReadAllAsync(cts.Token).ConfigureAwait(false))
                {
                    await pipe.WriteAsync(WithNewline(line), cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }, CancellationToken.None);

        try
        {
            await foreach (var line in ReadLinesAsync(pipe, cts.Token).ConfigureAwait(false))
                Accept(line);
        }
        finally
        {
            await cts.CancelAsync().ConfigureAwait(false);
            await writer.ConfigureAwait(false);
            lock (_gate)
            {
                _toCompanion = null;
                _companionVersion = null;
                _media = null;
                _audio = null;
                _deck = null;
                _devices = null;
                _notifications = null;
                _calendar = null;
                _hung = null;
            }
            games.SetForeground(null);
            Log.CompanionDisconnected(logger);
            connections.Broadcast(Serialize(HelperMessage.Create(false, null)));
        }
    }

    /// <summary>Newline-delimited lines, each at most <see cref="MediaProtocol.MaxPipeLineBytes"/>.</summary>
    private static async IAsyncEnumerable<byte[]> ReadLinesAsync(Stream stream, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var line = new ArrayBufferWriter<byte>(16 * 1024);
        try
        {
            while (true)
            {
                int n;
                try { n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { yield break; }
                catch (IOException) { yield break; }
                if (n == 0) yield break;

                var span = buffer.AsMemory(0, n);
                while (!span.IsEmpty)
                {
                    var nl = span.Span.IndexOf((byte)'\n');
                    var part = nl < 0 ? span : span[..nl];
                    if (line.WrittenCount + part.Length > MediaProtocol.MaxPipeLineBytes)
                        throw new InvalidOperationException("Companion sent an oversized message.");
                    line.Write(part.Span);
                    if (nl < 0) break;
                    if (line.WrittenCount > 0) yield return line.WrittenSpan.ToArray();
                    line.ResetWrittenCount();
                    span = span[(nl + 1)..];
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Validates one companion line, caches it and forwards it to phones.</summary>
    internal void Accept(byte[] line)
    {
        PipeEnvelope? e;
        try { e = JsonSerializer.Deserialize(line, ContractsJsonContext.Default.PipeEnvelope); }
        catch (JsonException) { Log.CompanionBadMessage(logger, "not valid JSON"); return; }
        if (e is null) return;

        switch (e.Type)
        {
            case PipeTypes.Hello:
                lock (_gate) _companionVersion = Clip(e.Version, 32);
                connections.Broadcast(Serialize(HelperMessage.Create(true, Clip(e.Version, 32))));
                break;

            case PipeTypes.Media when e.Media is { } m:
                var media = Serialize(SanitizeMedia(m));
                lock (_gate) _media = media;
                connections.Broadcast(media);
                break;

            case PipeTypes.Audio when e.Audio is { } a:
                var audio = Serialize(SanitizeAudio(a));
                lock (_gate) _audio = audio;
                connections.Broadcast(audio);
                break;

            case PipeTypes.Levels when e.Levels is { } l:
                var levels = Serialize(SanitizeLevels(l));
                foreach (var s in connections.Sessions)
                    if (s.WantsLevels) s.TryEnqueue(levels);
                break;

            case PipeTypes.Deck when e.Deck is { } d:
                var deck = Serialize(SanitizeDeck(d));
                lock (_gate) _deck = deck;
                connections.Broadcast(deck);
                break;

            case PipeTypes.Devices when e.Devices is { } dv:
                var devices = Serialize(SanitizeDevices(dv));
                lock (_gate) _devices = devices;
                connections.Broadcast(devices);
                break;

            case PipeTypes.Notifications when e.Notifications is { } nm:
                var notifications = JsonSerializer.SerializeToUtf8Bytes(SanitizeNotifications(nm), ContractsJsonContext.Default.NotificationsMessage);
                lock (_gate) _notifications = notifications;
                connections.Broadcast(notifications);
                break;

            case PipeTypes.Calendar when e.Calendar is { } cm:
                var calendar = JsonSerializer.SerializeToUtf8Bytes(SanitizeCalendar(cm), ContractsJsonContext.Default.CalendarMessage);
                lock (_gate) _calendar = calendar;
                connections.Broadcast(calendar);
                break;

            case PipeTypes.Hung when e.Hung is { } hm:
                var hung = JsonSerializer.SerializeToUtf8Bytes(SanitizeHung(hm), ContractsJsonContext.Default.HungMessage);
                lock (_gate) _hung = hung;
                connections.Broadcast(hung);
                break;

            case PipeTypes.EndResult when e.EndResult is { } er:
                connections.Broadcast(JsonSerializer.SerializeToUtf8Bytes(
                    new EndProcessResultMessage(Protocol.SchemaVersion, MediaProtocol.EndProcessResult,
                        Clip(er.Name, 64) ?? "", Math.Clamp(er.Ended, 0, 10_000), Clip(er.Error, 200)),
                    ContractsJsonContext.Default.EndProcessResultMessage));
                break;

            case PipeTypes.Foreground:
                games.SetForeground(e.Foreground); // validated there; null = nothing full screen
                break;

            case PipeTypes.HardwareRequest:
                if (e.ResetGame is { } reset) games.Reset(reset);
                if (e.GameTesting is { } testing) games.SetEnabled(testing);
                SendHardware(e.PsuWatts, e.Refresh == true);
                break;

            case PipeTypes.Image when e.Image is { } img:
                StoreImage(img);
                break;

            default:
                Log.CompanionBadMessage(logger, $"unexpected '{Clip(e.Type, 20)}'");
                break;
        }
    }

    /// <summary>
    /// The DexPanel window asked for the hardware summary (PsuWatts set: save the power supply first,
    /// 0 clears it). Built in the background; the answer goes back over the pipe.
    /// </summary>
    private void SendHardware(int? psuWatts, bool refresh)
    {
        if (psuWatts is { } w && !hardware.SetPsu(w == 0 ? null : w))
            Log.CompanionBadMessage(logger, "power supply wattage out of range");
        _ = Task.Run(async () =>
        {
            try
            {
                var report = await hardware.GetAsync(CancellationToken.None, refresh).ConfigureAwait(false);
                Send(new PipeEnvelope(PipeTypes.Hardware, Hardware: report));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.HardwareReportPart(logger, "the summary", $"{ex.GetType().Name}: {ex.Message}");
            }
        });
    }

    private void StoreImage(PipeImage img)
    {
        if (!ClientMessageParser.IsValidAppId(img.Id) || img.Mime is not ("image/png" or "image/jpeg")) return;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(img.Base64); }
        catch (FormatException) { return; }

        lock (_gate)
        {
            if (img.Kind == "art" && bytes.Length <= MaxArtBytes)
            {
                for (var n = _arts.First; n is not null; n = n.Next)
                    if (n.Value.Id == img.Id) { _arts.Remove(n); break; }
                _arts.AddFirst((img.Id, new Image(img.Mime, bytes)));
                while (_arts.Count > MaxArts) _arts.RemoveLast();
            }
            else if (img.Kind == "icon" && bytes.Length <= MaxIconBytes && img.Id.StartsWith("notif-", StringComparison.Ordinal))
            {
                // Notification pictures come and go: keep the newest few.
                if (!_icons.ContainsKey(img.Id)) _notificationPictures.Enqueue(img.Id);
                _icons[img.Id] = new Image(img.Mime, bytes);
                while (_notificationPictures.Count > MaxNotificationPictures) _icons.Remove(_notificationPictures.Dequeue());
            }
            else if (img.Kind == "icon" && bytes.Length <= MaxIconBytes && (_icons.Count < MaxIcons + MaxNotificationPictures || _icons.ContainsKey(img.Id)))
            {
                _icons[img.Id] = new Image(img.Mime, bytes);
            }
        }
    }

    // ─────────────────────────────────────────── validation

    internal static MediaMessage SanitizeMedia(MediaMessage m) => new(
        Protocol.SchemaVersion, MediaProtocol.Media,
        m.Available,
        Id(m.Source), Clip(m.SourceName, 40), Clip(m.Title, MaxText), Clip(m.Artist, MaxText), Clip(m.Album, MaxText),
        m.Status is MediaProtocol.Status.Playing or MediaProtocol.Status.Paused ? m.Status : MediaProtocol.Status.Stopped,
        m.PositionMs is >= 0 ? m.PositionMs : null,
        m.DurationMs is > 0 ? m.DurationMs : null,
        m.CanPlayPause, m.CanNext, m.CanPrevious, m.CanSeek, m.CanShuffle, m.CanRepeat,
        m.Shuffle,
        m.Repeat is MediaProtocol.RepeatModes.None or MediaProtocol.RepeatModes.Track or MediaProtocol.RepeatModes.List ? m.Repeat : null,
        Id(m.ArtId));

    internal static AudioMessage SanitizeAudio(AudioMessage a) => new(
        Protocol.SchemaVersion, MediaProtocol.Audio,
        a.Master is { } master ? new AudioMaster(Clip(master.Name, 80) ?? "Speakers", Math.Clamp(master.Volume, 0, 100), master.Muted) : null,
        (a.Apps ?? [])
            .Where(x => x is not null && ClientMessageParser.IsValidAppId(x.Id) && x.Id != MediaProtocol.MasterTarget)
            .DistinctBy(x => x.Id)
            .Take(MaxApps)
            .Select(x => new AudioApp(x.Id, Clip(x.Name, 60) ?? x.Id, Math.Clamp(x.Volume, 0, 100), x.Muted, x.Active, x.HasIcon))
            .ToArray());

    internal static LevelsMessage SanitizeLevels(LevelsMessage l) => new(
        Protocol.SchemaVersion, MediaProtocol.Levels, l.Ts,
        Level(l.Master),
        (l.Apps ?? new Dictionary<string, float>())
            .Where(kv => ClientMessageParser.IsValidAppId(kv.Key))
            .Take(MaxApps)
            .ToDictionary(kv => kv.Key, kv => Level(kv.Value), StringComparer.Ordinal));

    internal static DeckMessage SanitizeDeck(DeckMessage d) => new(
        Protocol.SchemaVersion, MediaProtocol.Deck,
        (d.Buttons ?? [])
            .Where(b => b is not null && ClientMessageParser.IsValidAppId(b.Id))
            .DistinctBy(b => b.Id)
            .Take(MaxDeckButtons)
            .Select(b => new DeckButton(
                b.Id,
                Clip(b.Label, 24) ?? b.Id,
                b.Icon is { Length: <= 32 } icon && icon.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-') ? icon : null,
                b.HasImage,
                b.Color is { Length: 7 } color && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit) ? color : null,
                b.Active,
                b.HasImage && b.ImageKey is { Length: > 0 and <= 16 } key && key.All(char.IsAsciiHexDigitLower) ? key : null))
            .ToArray());

    internal static HungMessage SanitizeHung(HungMessage m) => new(
        Protocol.SchemaVersion, MediaProtocol.Hung,
        (m.Apps ?? [])
            .Where(a => a is not null && ClientMessageParser.IsValidProcessName(a.Name))
            .DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .Select(a => new HungApp(a.Name, Clip(a.Title, 80) ?? a.Name, a.Since))
            .ToArray());

    internal static NotificationsMessage SanitizeNotifications(NotificationsMessage m) => new(
        Protocol.SchemaVersion, MediaProtocol.Notifications,
        (m.Items ?? [])
            .Where(n => n is not null && ClientMessageParser.IsValidAppId(n.Id) && n.Time > 0)
            .DistinctBy(n => n.Id)
            .OrderByDescending(n => n.Time)
            .Take(MaxNotifications)
            .Select(n => new PcNotification(
                n.Id,
                Clip(n.App, 40) ?? "App",
                Clip(n.Source, 40),
                Clip(n.Title, 160) ?? "",
                Clip(n.Body, 400),
                n.Time,
                n.HasImage))
            .ToArray());

    internal static CalendarMessage SanitizeCalendar(CalendarMessage m) => new(
        Protocol.SchemaVersion, MediaProtocol.Calendar,
        m.Configured,
        (m.Events ?? [])
            .Where(e => e is not null && ClientMessageParser.IsValidAppId(e.Id) && e.End >= e.Start)
            .DistinctBy(e => e.Id)
            .OrderBy(e => e.Start)
            .Take(MaxEvents)
            .Select(e => new CalendarEvent(
                e.Id,
                Clip(e.Title, 120) ?? "(no title)",
                e.Start,
                e.End,
                e.AllDay,
                Clip(e.Location, 120),
                Clip(e.Calendar, 40),
                e.Color is { Length: 7 } c && c[0] == '#' && c.Skip(1).All(char.IsAsciiHexDigit) ? c : null))
            .ToArray());

    internal static DevicesMessage SanitizeDevices(DevicesMessage m) => new(
        Protocol.SchemaVersion, MediaProtocol.Devices,
        (m.Devices ?? [])
            .Where(d => d is not null && ClientMessageParser.IsValidAppId(d.Id))
            .DistinctBy(d => d.Id)
            .Take(MaxDevices)
            .Select(d => new PeripheralDevice(
                d.Id,
                Clip(d.Name, 48) ?? "Device",
                PeripheralKinds.All.Contains(d.Kind) ? d.Kind : PeripheralKinds.Other,
                d.Connection is "bluetoothLE" ? "bluetoothLE" : "bluetooth",
                d.Connected,
                d.BatteryPct is { } b ? Math.Clamp(b, 0, 100) : null,
                d.SignalPct is { } s ? Math.Clamp(s, 0, 100) : null))
            .ToArray());

    private static float Level(float v) => float.IsFinite(v) ? Math.Clamp(MathF.Round(v, 3), 0f, 1f) : 0f;

    private static string? Id(string? s) => s is not null && ClientMessageParser.IsValidAppId(s) ? s : null;

    private static string? Clip(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        if (t.Length > max) t = t[..max];
        // Strip control characters (they have no place in a label).
        return t.Any(char.IsControl) ? new string(t.Where(c => !char.IsControl(c)).ToArray()) : t;
    }

    private static byte[] Serialize(HelperMessage m) => JsonSerializer.SerializeToUtf8Bytes(m, ContractsJsonContext.Default.HelperMessage);
    private static byte[] Serialize(MediaMessage m) => JsonSerializer.SerializeToUtf8Bytes(m, ContractsJsonContext.Default.MediaMessage);
    private static byte[] Serialize(AudioMessage m) => JsonSerializer.SerializeToUtf8Bytes(m, ContractsJsonContext.Default.AudioMessage);
    private static byte[] Serialize(DevicesMessage m) => JsonSerializer.SerializeToUtf8Bytes(m, ContractsJsonContext.Default.DevicesMessage);
    private static byte[] Serialize(DeckMessage m) => JsonSerializer.SerializeToUtf8Bytes(m, ContractsJsonContext.Default.DeckMessage);
    private static byte[] Serialize(LevelsMessage m) => JsonSerializer.SerializeToUtf8Bytes(m, ContractsJsonContext.Default.LevelsMessage);
}
