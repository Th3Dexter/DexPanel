using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using DexPanel.Agent.Configuration;
using DexPanel.Agent.Media;
using DexPanel.Agent.WebSockets;
using DexPanel.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace DexPanel.Agent.Tests;

public class MediaParserTests
{
    private static ClientMessageParser.Result Parse(string json) => ClientMessageParser.Parse(Encoding.UTF8.GetBytes(json));

    [Theory]
    [InlineData("""{"v":1,"type":"media","action":"playPause"}""")]
    [InlineData("""{"v":1,"type":"media","action":"next"}""")]
    [InlineData("""{"v":1,"type":"media","action":"previous"}""")]
    [InlineData("""{"v":1,"type":"media","action":"seek","positionMs":61000}""")]
    [InlineData("""{"v":1,"type":"media","action":"shuffle","shuffle":true}""")]
    [InlineData("""{"v":1,"type":"media","action":"repeat","repeat":"track"}""")]
    [InlineData("""{"v":1,"type":"volume","target":"master","volume":40}""")]
    [InlineData("""{"v":1,"type":"volume","target":"spotify","muted":true}""")]
    [InlineData("""{"v":1,"type":"subscribe","levels":true}""")]
    public void Accepts_valid_media_messages(string json) => Assert.True(Parse(json).Ok, Parse(json).Error);

    [Theory]
    [InlineData("""{"v":1,"type":"media","action":"format-c"}""")]                         // unknown action
    [InlineData("""{"v":1,"type":"media","action":"next","positionMs":5}""")]               // extra parameter
    [InlineData("""{"v":1,"type":"media","action":"seek"}""")]                              // missing position
    [InlineData("""{"v":1,"type":"media","action":"seek","positionMs":-1}""")]
    [InlineData("""{"v":1,"type":"media","action":"repeat","repeat":"forever"}""")]
    [InlineData("""{"v":1,"type":"media","action":"shuffle","shuffle":"yes"}""")]           // wrong JSON type
    [InlineData("""{"v":1,"type":"volume","target":"master"}""")]                           // neither volume nor muted
    [InlineData("""{"v":1,"type":"volume","target":"master","volume":40,"muted":true}""")]  // both
    [InlineData("""{"v":1,"type":"volume","target":"master","volume":101}""")]
    [InlineData("""{"v":1,"type":"volume","target":"../etc","volume":10}""")]              // bad id
    [InlineData("""{"v":1,"type":"volume","target":"Spotify","volume":10}""")]             // ids are lower case
    [InlineData("""{"v":1,"type":"subscribe"}""")]
    [InlineData("""{"v":1,"type":"subscribe","levels":true,"token":"x"}""")]                // property of another type
    [InlineData("""{"v":1,"type":"auth","token":"ABCD2345","clientId":"client-01","action":"next"}""")]
    [InlineData("""{"v":1,"type":"pong","ts":1,"levels":true}""")]
    public void Rejects_invalid_media_messages(string json) => Assert.False(Parse(json).Ok);

    [Fact]
    public void Parses_values()
    {
        var seek = Assert.IsType<MediaCommandClientMessage>(Parse("""{"v":1,"type":"media","action":"seek","positionMs":61000}""").Message);
        Assert.Equal(61000, seek.PositionMs);
        var vol = Assert.IsType<VolumeClientMessage>(Parse("""{"v":1,"type":"volume","target":"discord","volume":35}""").Message);
        Assert.Equal(("discord", 35, (bool?)null), (vol.Target, vol.Volume, vol.Muted));
        var sub = Assert.IsType<SubscribeClientMessage>(Parse("""{"v":1,"type":"subscribe","levels":false}""").Message);
        Assert.False(sub.Levels);
    }
}

public class MediaHubTests
{
    private static ConnectionManager Connections() => new(new AgentOptions(), NullLogger<ConnectionManager>.Instance);

    private static MediaMessage Media(string? title = "Song", string status = "playing", string? artId = "a0123456789abcdef") => new(
        1, "media", true, "spotify", "Spotify", title, "Artist", "Album", status, 61000, 214000,
        true, true, true, true, true, true, false, "none", artId);

    [Fact]
    public void Sanitizes_what_the_companion_sends()
    {
        var m = MediaHub.SanitizeMedia(Media(title: new string('x', 1000), status: "exploding", artId: "../../x") with { V = 9, Type = "evil", Repeat = "forever", PositionMs = -5 });
        Assert.Equal((1, "media"), (m.V, m.Type));
        Assert.Equal(300, m.Title!.Length);
        Assert.Equal("stopped", m.Status);
        Assert.Null(m.ArtId);
        Assert.Null(m.Repeat);
        Assert.Null(m.PositionMs);

        var a = MediaHub.SanitizeAudio(new AudioMessage(1, "audio", new AudioMaster("Speakers", 140, false),
        [
            new AudioApp("spotify", "Spotify", 65, false, true, true),
            new AudioApp("spotify", "Duplicate", 10, false, true, true),
            new AudioApp("master", "Fake master", 10, false, true, false),
            new AudioApp("BAD ID", "Bad", 10, false, true, false),
            new AudioApp("discord", "Disc\u0007ord", -4, true, false, false),
        ]));
        Assert.Equal(100, a.Master!.Volume);
        Assert.Equal(["spotify", "discord"], a.Apps.Select(x => x.Id));
        Assert.Equal(("Discord", 0), (a.Apps[1].Name, a.Apps[1].Volume));

        var l = MediaHub.SanitizeLevels(new LevelsMessage(1, "levels", 5, float.NaN, new Dictionary<string, float> { ["spotify"] = 3f, ["BAD"] = 0.5f }));
        Assert.Equal(0f, l.Master);
        Assert.Equal(1f, l.Apps["spotify"]);
        Assert.False(l.Apps.ContainsKey("BAD"));
    }

    [Fact]
    public async Task Companion_over_the_pipe_end_to_end()
    {
        var log = new ListLogger();
        var pipeName = $"DexPanel.Test.{Guid.NewGuid():N}"; // never the installed agent's pipe
        var dir = Directory.CreateTempSubdirectory("dexpanel-hw-");
        var games = new DexPanel.Agent.Hardware.GameTracker(Path.Combine(dir.FullName, "games.json"), new DexPanel.Agent.Hardware.NoFrames(), Path.Combine(dir.FullName, "game-testing.on"));
        using var hardware = new DexPanel.Agent.Hardware.HardwareReportService(
            new DexPanel.Agent.Hardware.PowerPeaks(Path.Combine(dir.FullName, "peaks.txt")), games, Path.Combine(dir.FullName, "psu.txt"),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DexPanel.Agent.Hardware.HardwareReportService>.Instance);
        var hub = new MediaHub(Connections(), new AgentInfo("1.0.0", "ABCD-2345", "http://x/setup", "https://x/#pair=ABCD2345", "https://x"), hardware, games, log) { PipeName = pipeName };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await hub.StartAsync(cts.Token);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(cts.Token);
            using var reader = new StreamReader(pipe, leaveOpen: true);

            async Task Send(PipeEnvelope e)
            {
                await pipe.WriteAsync(MediaHub.WithNewline(JsonSerializer.SerializeToUtf8Bytes(e, ContractsJsonContext.Default.PipeEnvelope)), cts.Token);
            }

            // A fresh companion first gets the pairing details for its window…
            var info = JsonSerializer.Deserialize(await reader.ReadLineAsync(cts.Token) ?? "", ContractsJsonContext.Default.PipeEnvelope)!;
            Assert.Equal((PipeTypes.Agent, "ABCD-2345"), (info.Type, info.Agent!.PairingCode));

            // …then whether levels are wanted (nobody subscribed → false).
            var first = JsonSerializer.Deserialize(await reader.ReadLineAsync(cts.Token) ?? "", ContractsJsonContext.Default.PipeEnvelope)!;
            Assert.Equal((PipeTypes.Levels, (bool?)false), (first.Type, first.LevelsEnabled));

            await Send(new PipeEnvelope(PipeTypes.Hello, Version: "1.0.0"));
            await Send(new PipeEnvelope(PipeTypes.Image, Image: new PipeImage("art", "a0123456789abcdef", "image/jpeg", Convert.ToBase64String([0xFF, 0xD8, 1, 2, 3]))));
            await Send(new PipeEnvelope(PipeTypes.Image, Image: new PipeImage("icon", "spotify", "image/svg+xml", "PHN2Zz4=")));  // wrong type: ignored
            await Send(new PipeEnvelope(PipeTypes.Media, Media: Media()));
            await WaitUntil(() => hub.Snapshot().Count == 2, hub, log, cts.Token);

            var snapshot = hub.Snapshot().Select(b => Encoding.UTF8.GetString(b)).ToArray();
            Assert.Contains("\"type\":\"helper\",\"connected\":true,\"version\":\"1.0.0\"", snapshot[0], StringComparison.Ordinal);
            Assert.Contains("\"title\":\"Song\"", snapshot[1], StringComparison.Ordinal);
            Assert.Equal([0xFF, 0xD8, 1, 2, 3], hub.GetArt("a0123456789abcdef")!.Bytes);
            Assert.Null(hub.GetIcon("spotify"));

            // A phone command is forwarded to the companion.
            hub.HandleCommand(new MediaCommandClientMessage("seek", 90000, null, null));
            var cmd = JsonSerializer.Deserialize(await reader.ReadLineAsync(cts.Token) ?? "", ContractsJsonContext.Default.PipeEnvelope)!;
            Assert.Equal((PipeTypes.Command, "seek", (long?)90000), (cmd.Type, cmd.Command!.Action, cmd.Command.PositionMs));

            hub.HandleVolume(new VolumeClientMessage("discord", null, true));
            cmd = JsonSerializer.Deserialize(await reader.ReadLineAsync(cts.Token) ?? "", ContractsJsonContext.Default.PipeEnvelope)!;
            Assert.Equal(("volume", "discord", (bool?)true), (cmd.Command!.Action, cmd.Command.Target, cmd.Command.Muted));

            // The DexPanel window asks for the hardware summary, saving its power supply first.
            await Send(new PipeEnvelope(PipeTypes.HardwareRequest, PsuWatts: 750));
            var hw = JsonSerializer.Deserialize(await reader.ReadLineAsync(cts.Token) ?? "", ContractsJsonContext.Default.PipeEnvelope)!;
            Assert.Equal((PipeTypes.Hardware, HwProtocol.Report, (int?)750), (hw.Type, hw.Hardware!.Type, hw.Hardware.Power.PsuW));
            await Send(new PipeEnvelope(PipeTypes.HardwareRequest, PsuWatts: 99_999)); // out of range: kept as it was
            hw = JsonSerializer.Deserialize(await reader.ReadLineAsync(cts.Token) ?? "", ContractsJsonContext.Default.PipeEnvelope)!;
            Assert.Equal(750, hw.Hardware!.Power.PsuW);

            // Game testing is off until the owner starts it; then a full-screen game in front is
            // measured; an invalid one is ignored.
            await Send(new PipeEnvelope(PipeTypes.Foreground, Foreground: new ForegroundApp("cs2", "Counter-Strike 2")));
            await Task.Delay(200, cts.Token);
            Assert.False(games.Active);
            await Send(new PipeEnvelope(PipeTypes.HardwareRequest, GameTesting: true));
            hw = JsonSerializer.Deserialize(await reader.ReadLineAsync(cts.Token) ?? "", ContractsJsonContext.Default.PipeEnvelope)!;
            Assert.True(hw.Hardware!.GameTesting);
            Assert.True(games.Active);
            await Send(new PipeEnvelope(PipeTypes.Foreground, Foreground: new ForegroundApp("../evil", "x")));
            await WaitUntil(() => !games.Active, hub, log, cts.Token);

            // Garbage does not break the connection.
            await pipe.WriteAsync("not json\n{\"type\":\"media\"}\n"u8.ToArray(), cts.Token);
            await Send(new PipeEnvelope(PipeTypes.Media, Media: Media(title: "Next song")));
            await WaitUntil(() => hub.Snapshot() is { Count: 2 } snap && Encoding.UTF8.GetString(snap[1]).Contains("Next song", StringComparison.Ordinal), hub, log, cts.Token);

            // Companion gone → helper shows disconnected, cached state is dropped.
            await pipe.DisposeAsync();
            await WaitUntil(() => !hub.CompanionConnected, hub, log, cts.Token);
            Assert.Single(hub.Snapshot());
        }
        finally
        {
            await hub.StopAsync(CancellationToken.None);
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Waits up to 8 s; on timeout fails with the hub's state and log (diagnosable from a CI/user log).</summary>
    private static async Task WaitUntil(Func<bool> condition, MediaHub hub, ListLogger log, CancellationToken ct)
    {
        var until = DateTime.UtcNow.AddSeconds(8);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                var snapshot = string.Join(" | ", hub.Snapshot().Select(b => Encoding.UTF8.GetString(b)));
                Assert.Fail($"Timed out. companionConnected={hub.CompanionConnected}; snapshot={snapshot}; log={string.Join(" | ", log.Lines)}");
            }
            await Task.Delay(20, ct);
        }
    }

    private sealed class ListLogger : Microsoft.Extensions.Logging.ILogger<MediaHub>
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();
        public IEnumerable<string> Lines => _lines;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue($"{logLevel}: {formatter(state, exception)}");
    }
}
