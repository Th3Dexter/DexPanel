using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DexPanel.Contracts;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DexPanel.Companion;

/// <summary>
/// Now playing from the Windows media session (System Media Transport Controls): the same source
/// as the media flyout next to the volume icon. Works with Spotify, browsers and most players.
/// Spotify is preferred when several sessions exist.
/// </summary>
internal sealed class MediaSource
{
    private const int MaxArtBytes = 2 * 1024 * 1024;
    private static readonly TimeSpan ArtRetryWindow = TimeSpan.FromSeconds(5);

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _current;
    private string? _trackKey;
    private DateTime _trackChangedAt;
    private string? _artId;
    private byte[]? _artHash;

    public sealed record Snapshot(MediaMessage Message, PipeImage? NewArt);

    public async Task<Snapshot> ReadAsync()
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
        var session = Pick(_manager);
        _current = session;
        if (session is null) return new Snapshot(Empty(), null);

        GlobalSystemMediaTransportControlsSessionMediaProperties? props;
        try { props = await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false); }
        catch (COMException) { return new Snapshot(Empty(), null); } // the app is closing

        var info = session.GetPlaybackInfo();
        var timeline = session.GetTimelineProperties();
        var controls = info.Controls;
        var (sourceId, sourceName) = DescribeSource(session.SourceAppUserModelId);

        var status = info.PlaybackStatus switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaProtocol.Status.Playing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaProtocol.Status.Paused,
            _ => MediaProtocol.Status.Stopped,
        };

        long? duration = null, position = null;
        var length = timeline.EndTime - timeline.StartTime;
        if (length > TimeSpan.Zero)
        {
            duration = (long)length.TotalMilliseconds;
            var pos = timeline.Position - timeline.StartTime;
            // The app reports its position only now and then; extrapolate while playing.
            if (status == MediaProtocol.Status.Playing && timeline.LastUpdatedTime.Year > 2000)
                pos += DateTimeOffset.Now - timeline.LastUpdatedTime;
            position = (long)Math.Clamp(pos.TotalMilliseconds, 0, length.TotalMilliseconds);
        }

        // Cover art: read when the track changes, and for a few seconds after (some apps publish
        // the new thumbnail a moment after the new title).
        PipeImage? newArt = null;
        var key = $"{sourceId}|{props.Title}|{props.Artist}|{props.AlbumTitle}";
        if (key != _trackKey)
        {
            _trackKey = key;
            _trackChangedAt = DateTime.UtcNow;
            _artId = null;
            _artHash = null;
        }
        var sinceChange = DateTime.UtcNow - _trackChangedAt;
        if (sinceChange < ArtRetryWindow || (_artId is null && sinceChange < ArtRetryWindow * 3))
            newArt = await ReadArtAsync(props.Thumbnail).ConfigureAwait(false);

        var repeat = info.AutoRepeatMode switch
        {
            MediaPlaybackAutoRepeatMode.None => MediaProtocol.RepeatModes.None,
            MediaPlaybackAutoRepeatMode.Track => MediaProtocol.RepeatModes.Track,
            MediaPlaybackAutoRepeatMode.List => MediaProtocol.RepeatModes.List,
            _ => null,
        };

        var message = new MediaMessage(
            Protocol.SchemaVersion, MediaProtocol.Media, true,
            sourceId, sourceName,
            NullIfEmpty(props.Title), NullIfEmpty(props.Artist), NullIfEmpty(props.AlbumTitle),
            status, position, duration,
            controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled,
            controls.IsNextEnabled, controls.IsPreviousEnabled,
            controls.IsPlaybackPositionEnabled && duration is not null,
            controls.IsShuffleEnabled, controls.IsRepeatEnabled,
            info.IsShuffleActive, repeat,
            _artId);
        return new Snapshot(message, newArt);
    }

    public async Task ExecuteAsync(PipeCommand c)
    {
        var s = _current;
        if (s is null) return;
        try
        {
            switch (c.Action)
            {
                case MediaProtocol.Actions.PlayPause:
                    await s.TryTogglePlayPauseAsync().AsTask().ConfigureAwait(false);
                    break;
                case MediaProtocol.Actions.Next:
                    await s.TrySkipNextAsync().AsTask().ConfigureAwait(false);
                    break;
                case MediaProtocol.Actions.Previous:
                    await s.TrySkipPreviousAsync().AsTask().ConfigureAwait(false);
                    break;
                case MediaProtocol.Actions.Seek when c.PositionMs is { } ms:
                    var start = s.GetTimelineProperties().StartTime;
                    await s.TryChangePlaybackPositionAsync((start + TimeSpan.FromMilliseconds(ms)).Ticks).AsTask().ConfigureAwait(false);
                    break;
                case MediaProtocol.Actions.Shuffle when c.Shuffle is { } on:
                    await s.TryChangeShuffleActiveAsync(on).AsTask().ConfigureAwait(false);
                    break;
                case MediaProtocol.Actions.Repeat when c.Repeat is { } r:
                    var mode = r switch
                    {
                        MediaProtocol.RepeatModes.Track => MediaPlaybackAutoRepeatMode.Track,
                        MediaProtocol.RepeatModes.List => MediaPlaybackAutoRepeatMode.List,
                        _ => MediaPlaybackAutoRepeatMode.None,
                    };
                    await s.TryChangeAutoRepeatModeAsync(mode).AsTask().ConfigureAwait(false);
                    break;
            }
        }
        catch (COMException) { /* the app went away or refused; the next snapshot shows the truth */ }
    }

    private static GlobalSystemMediaTransportControlsSession? Pick(GlobalSystemMediaTransportControlsSessionManager manager)
    {
        var sessions = manager.GetSessions();
        GlobalSystemMediaTransportControlsSession? playing = null;
        foreach (var s in sessions)
        {
            if (s.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
            if (playing is null || (IsSpotify(s) && !IsSpotify(playing))) playing = s;
        }
        if (playing is not null) return playing;
        foreach (var s in sessions)
            if (IsSpotify(s)) return s;
        return manager.GetCurrentSession() ?? (sessions.Count > 0 ? sessions[0] : null);
    }

    private static bool IsSpotify(GlobalSystemMediaTransportControlsSession s) =>
        s.SourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase);

    /// <summary>"Spotify.exe", "SpotifyAB.SpotifyMusic_…!Spotify", "Chrome", "MSEdge" → (id, display name).</summary>
    internal static (string Id, string Name) DescribeSource(string appUserModelId)
    {
        var a = appUserModelId.ToLowerInvariant();
        if (a.Contains("spotify", StringComparison.Ordinal)) return ("spotify", "Spotify");
        if (a.Contains("chrome", StringComparison.Ordinal)) return ("chrome", "Chrome");
        if (a.Contains("msedge", StringComparison.Ordinal)) return ("edge", "Edge");
        if (a.Contains("firefox", StringComparison.Ordinal)) return ("firefox", "Firefox");
        if (a.Contains("opera", StringComparison.Ordinal)) return ("opera", "Opera");
        if (a.Contains("vlc", StringComparison.Ordinal)) return ("vlc", "VLC");

        var name = appUserModelId;
        var bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = name.Trim();
        if (name.Length == 0) name = "Media";
        return (AudioSource.ToAppId(name), name.Length > 40 ? name[..40] : name);
    }

    private async Task<PipeImage?> ReadArtAsync(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null) return null;
        try
        {
            using var stream = await thumbnail.OpenReadAsync().AsTask().ConfigureAwait(false);
            if (stream.Size is 0 or > MaxArtBytes)
            {
                CompanionLog.Write($"Cover art skipped: size {stream.Size} bytes");
                return null;
            }
            var bytes = new byte[stream.Size];
            using (var s = stream.AsStreamForRead())
                await s.ReadExactlyAsync(bytes).ConfigureAwait(false);

            var hash = SHA256.HashData(bytes);
            if (_artHash is not null && hash.AsSpan().SequenceEqual(_artHash)) return null; // unchanged
            var mime = bytes is [0x89, 0x50, ..] ? "image/png" : bytes is [0xFF, 0xD8, ..] ? "image/jpeg" : null;
            if (mime is null)
            {
                CompanionLog.Write($"Cover art skipped: unknown format ({stream.ContentType}, starts {Convert.ToHexString(bytes.AsSpan(0, Math.Min(4, bytes.Length)))})");
                return null;
            }

            _artHash = hash;
            _artId = "a" + Convert.ToHexStringLower(hash.AsSpan(0, 8));
            return new PipeImage("art", _artId, mime, Convert.ToBase64String(bytes));
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or EndOfStreamException or InvalidOperationException)
        {
            CompanionLog.Write("Cover art", ex);
            return null;
        }
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static MediaMessage Empty() => new(
        Protocol.SchemaVersion, MediaProtocol.Media, false, null, null, null, null, null,
        MediaProtocol.Status.Stopped, null, null, false, false, false, false, false, false, null, null, null);
}
