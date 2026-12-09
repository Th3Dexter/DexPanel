namespace DexPanel.Contracts;

// ───────────── Media & audio (agent → phone) ─────────────
// The data comes from DexPanel Companion, which runs in the signed-in user's session
// (the agent service runs as SYSTEM and cannot see the user's media or audio sessions).

public static class MediaProtocol
{
    // server → client
    public const string Media = "media";
    public const string Audio = "audio";
    public const string Levels = "levels";
    public const string Helper = "helper";
    public const string Deck = "deck";
    public const string Devices = "devices";
    public const string Notifications = "notifications";
    public const string Calendar = "calendar";
    public const string Hung = "hung";
    public const string EndProcessResult = "endProcessResult";

    // client → server
    public const string MediaCommand = "media";
    public const string Volume = "volume";
    public const string Subscribe = "subscribe";
    public const string DeckPress = "deck";
    public const string EndProcess = "endProcess";
    public const string Notification = "notification";

    public static class Actions
    {
        public const string PlayPause = "playPause";
        public const string Next = "next";
        public const string Previous = "previous";
        public const string Seek = "seek";
        public const string Shuffle = "shuffle";
        public const string Repeat = "repeat";
        public const string Volume = "volume";
        public const string DeckPress = "deckPress";
        public const string EndProcess = "endProcess";
        public const string DismissNotification = "dismiss";
        public const string ClearNotifications = "clear";
    }

    public static class Status
    {
        public const string Playing = "playing";
        public const string Paused = "paused";
        public const string Stopped = "stopped";
    }

    public static class RepeatModes
    {
        public const string None = "none";
        public const string Track = "track";
        public const string List = "list";
    }

    /// <summary>Volume target for the default output device.</summary>
    public const string MasterTarget = "master";

    /// <summary>Pipe the agent serves and the companion connects to.</summary>
    public const string PipeName = "DexPanel.Companion";

    /// <summary>Largest single line on the companion pipe (cover art is base64 inside it).</summary>
    public const int MaxPipeLineBytes = 4 * 1024 * 1024;
}

/// <summary>Now playing (Windows media session: Spotify, browsers, players). Sent on change and every few seconds.</summary>
public sealed record MediaMessage(
    int V,
    string Type,
    bool Available,
    string? Source,
    string? SourceName,
    string? Title,
    string? Artist,
    string? Album,
    string Status,
    long? PositionMs,
    long? DurationMs,
    bool CanPlayPause,
    bool CanNext,
    bool CanPrevious,
    bool CanSeek,
    bool CanShuffle,
    bool CanRepeat,
    bool? Shuffle,
    string? Repeat,
    string? ArtId);

/// <summary>Output device and per-application volumes. Sent on change and every few seconds.</summary>
public sealed record AudioMessage(int V, string Type, AudioMaster? Master, IReadOnlyList<AudioApp> Apps);

public sealed record AudioMaster(string Name, int Volume, bool Muted);

/// <summary>One application with audio sessions (several sessions of one app are combined).</summary>
public sealed record AudioApp(string Id, string Name, int Volume, bool Muted, bool Active, bool HasIcon);

/// <summary>Live peak levels, 0–1 linear, ~12× per second; only to clients that subscribed.</summary>
public sealed record LevelsMessage(int V, string Type, long Ts, float Master, IReadOnlyDictionary<string, float> Apps);

/// <summary>Whether DexPanel Companion is connected (media and audio need it).</summary>
public sealed record HelperMessage(int V, string Type, bool Connected, string? Version)
{
    public static HelperMessage Create(bool connected, string? version) =>
        new(Protocol.SchemaVersion, MediaProtocol.Helper, connected, version);
}

/// <summary>
/// Stream Deck buttons as defined on the PC (deck.json in the user's profile). The phone only ever
/// sends "button X was pressed"; what a button does is known to the companion alone.
/// </summary>
public sealed record DeckMessage(int V, string Type, IReadOnlyList<DeckButton> Buttons);

/// <param name="Icon">Built-in icon name (e.g. "mic-off") when the button has no picture.</param>
/// <param name="HasImage">A picture is available at /api/media/icon/deck-{Id}.</param>
/// <param name="Color">Optional accent, "#RRGGBB".</param>
/// <param name="Active">For toggles (microphone muted): the current state; null otherwise.</param>
/// <param name="ImageKey">Changes when the picture changes, so the phone fetches the new one.</param>
public sealed record DeckButton(string Id, string Label, string? Icon, bool HasImage, string? Color, bool? Active, string? ImageKey = null);

/// <summary>Paired wireless devices (Bluetooth): headphones, mice, keyboards, controllers…</summary>
public sealed record DevicesMessage(int V, string Type, IReadOnlyList<PeripheralDevice> Devices);

/// <param name="Id">Stable id (Windows' device container).</param>
/// <param name="Kind">One of <see cref="PeripheralKinds"/>.</param>
/// <param name="Connection">"bluetooth" (classic) or "bluetoothLE".</param>
/// <param name="BatteryPct">0–100 when the device reports it, otherwise null.</param>
/// <param name="SignalPct">0–100 from the radio signal strength when Windows knows it, otherwise null.</param>
public sealed record PeripheralDevice(string Id, string Name, string Kind, string Connection, bool Connected, int? BatteryPct, int? SignalPct);

public static class PeripheralKinds
{
    public const string Headphones = "headphones";
    public const string Headset = "headset";
    public const string Speaker = "speaker";
    public const string Mouse = "mouse";
    public const string Keyboard = "keyboard";
    public const string Gamepad = "gamepad";
    public const string Phone = "phone";
    public const string Watch = "watch";
    public const string Computer = "computer";
    public const string Other = "other";

    public static readonly string[] All = [Headphones, Headset, Speaker, Mouse, Keyboard, Gamepad, Phone, Watch, Computer, Other];
}

/// <summary>Windows notifications (toasts) seen on the PC, newest first.</summary>
public sealed record NotificationsMessage(int V, string Type, IReadOnlyList<PcNotification> Items);

/// <param name="Id">Stable id (unique per notification).</param>
/// <param name="App">The app that sent it ("Discord", "Chrome").</param>
/// <param name="Source">For browser notifications the website ("YouTube", "twitch.tv"); otherwise null.</param>
/// <param name="Time">Arrival, Unix milliseconds.</param>
/// <param name="HasImage">A picture (sender's avatar, site icon) is at /api/media/icon/notif-{Id}.</param>
public sealed record PcNotification(string Id, string App, string? Source, string Title, string? Body, long Time, bool HasImage);

/// <summary>
/// Calendar events from the iCal links set in the DexPanel app, around the current month
/// (recurring events already expanded).
/// </summary>
/// <param name="Configured">False until a calendar link is added (the phone shows how).</param>
public sealed record CalendarMessage(int V, string Type, bool Configured, IReadOnlyList<CalendarEvent> Events);

/// <param name="Start">Unix milliseconds. All-day events: local midnight of the first day.</param>
/// <param name="End">Unix milliseconds (exclusive).</param>
/// <param name="Color">The calendar's colour, "#RRGGBB".</param>
public sealed record CalendarEvent(string Id, string Title, long Start, long End, bool AllDay, string? Location, string? Calendar, string? Color);

/// <summary>Apps whose windows don't respond ("Not responding" in Windows), checked every few seconds.</summary>
public sealed record HungMessage(int V, string Type, IReadOnlyList<HungApp> Apps);

/// <param name="Name">Process name, as in the process list ("chrome").</param>
/// <param name="Title">The window's title.</param>
/// <param name="Since">Unix ms when it was first seen not responding.</param>
public sealed record HungApp(string Name, string Title, long Since);

/// <summary>What happened when the phone asked to end an app.</summary>
/// <param name="Ended">Processes ended.</param>
/// <param name="Error">Why (some) could not be ended; null when all were.</param>
public sealed record EndProcessResultMessage(int V, string Type, string Name, int Ended, string? Error);

// ───────────── Companion ⇄ agent (local named pipe, newline-delimited JSON) ─────────────

/// <summary>
/// One line on the pipe. Companion → agent: hello, media, audio, levels, image.
/// Agent → companion: command, levels (LevelsEnabled).
/// </summary>
public sealed record PipeEnvelope(
    string Type,
    string? Version = null,
    MediaMessage? Media = null,
    AudioMessage? Audio = null,
    LevelsMessage? Levels = null,
    PipeImage? Image = null,
    PipeCommand? Command = null,
    bool? LevelsEnabled = null,
    DeckMessage? Deck = null,
    AgentInfo? Agent = null,
    DevicesMessage? Devices = null,
    NotificationsMessage? Notifications = null,
    CalendarMessage? Calendar = null,
    HungMessage? Hung = null,
    EndProcessResultMessage? EndResult = null,
    HardwareReport? Hardware = null,
    int? PsuWatts = null,
    ForegroundApp? Foreground = null,
    string? ResetGame = null,
    bool? GameTesting = null,
    bool? Refresh = null);

/// <summary>
/// Agent → companion on connect: what the DexPanel window shows for setting up a phone.
/// Only local, signed-in users can open the pipe (the same people who can use this PC's screen).
/// </summary>
public sealed record AgentInfo(string Version, string PairingCode, string SetupUrl, string PairingUrl, string AppUrl);

public static class PipeTypes
{
    public const string Hello = "hello";
    public const string Media = "media";
    public const string Audio = "audio";
    public const string Levels = "levels";
    public const string Image = "image";
    public const string Command = "command";
    public const string Deck = "deck";
    public const string Agent = "agent";
    public const string Devices = "devices";
    public const string Notifications = "notifications";
    public const string Calendar = "calendar";
    public const string Hung = "hung";
    public const string EndResult = "endResult";
    /// <summary>
    /// Companion → agent: send the hardware report. <c>PsuWatts</c> set: save it first (0 clears it);
    /// <c>ResetGame</c> set: drop that game's test, so it is tested again the next time it is played;
    /// <c>GameTesting</c> set: turn game testing on or off; <c>Refresh</c>: read the parts again now.
    /// </summary>
    public const string HardwareRequest = "hwRequest";
    /// <summary>Agent → companion: the hardware report.</summary>
    public const string Hardware = "hwReport";
    /// <summary>Companion → agent: the full-screen app in front changed (<c>Foreground</c> null: none).</summary>
    public const string Foreground = "foreground";
}

/// <summary>Cover art (Kind "art") or an application icon (Kind "icon"), PNG or JPEG.</summary>
public sealed record PipeImage(string Kind, string Id, string Mime, string Base64);

/// <summary>A validated phone command forwarded to the companion.</summary>
public sealed record PipeCommand(
    string Action,
    string? Target = null,
    long? PositionMs = null,
    int? Volume = null,
    bool? Muted = null,
    bool? Shuffle = null,
    string? Repeat = null);
