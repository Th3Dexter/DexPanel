using DexPanel.Contracts;
using DexPanel.Monitoring.Inventory;
using Xunit;

namespace DexPanel.Monitoring.Tests;

public sealed class GameTestsTests
{
    private static readonly DateTimeOffset Now = HardwareAdvisorTests.Now;

    private static GameSample Sample(double gpu, double cpu = 30, double core = 50, double ram = 55, double gpuTemp = 70, double cpuTemp = 75) =>
        new(gpu, cpu, [core, 20], ram, gpuTemp, cpuTemp);

    /// <summary>One second of play at a steady frame rate, with every 100th frame <paramref name="hitchMs"/> long.</summary>
    private static double[] Frames(double fps, double hitchMs = 0)
    {
        var frames = new double[(int)fps];
        for (var i = 0; i < frames.Length; i++) frames[i] = hitchMs > 0 && i % 100 == 0 ? hitchMs : 1000 / fps;
        return frames;
    }

    [Theory]
    [InlineData(97, 40, 60, Limiter.Gpu)]
    [InlineData(70, 35, 98, Limiter.Cpu)]       // one core maxed: the main thread
    [InlineData(70, 92, 80, Limiter.Cpu)]       // the whole CPU maxed
    [InlineData(55, 30, 50, Limiter.Neither)]   // FPS cap / V-Sync
    public void Each_sample_is_booked_to_what_limited_it(double gpu, double cpu, double core, Limiter expected)
    {
        Assert.Equal(expected, GameTests.Classify(gpu, cpu, [core, 10]));
    }

    [Fact]
    public void A_paused_game_is_not_measured()
    {
        var t = new GameTests();
        Assert.False(t.Add("wot", "World of Tanks", 144, Sample(gpu: 10), 1, Frames(60), Now));
        Assert.Empty(t.Results());
    }

    [Fact]
    public void A_test_runs_for_20_minutes_of_play_then_is_frozen()
    {
        var t = new GameTests();
        var finished = false;
        for (var s = 0; s < 20 * 60; s++)
            finished = t.Add("worldoftanks", "World of Tanks", 144, Sample(gpu: s % 10 < 7 ? 97 : 60, ram: 50 + s % 10), 1, Frames(144), Now);
        Assert.True(finished);
        Assert.False(t.NeedsMeasuring("worldoftanks"));
        Assert.True(t.NeedsMeasuring("cs2"));

        var g = Assert.Single(t.Results());
        Assert.Equal(("done", 20.0, 144.0, 144), (g.State, g.Minutes, g.AvgFps, g.RefreshHz));
        Assert.Equal((70, 0, 30, "gpu"), (g.GpuPct, g.CpuPct, g.OtherPct, g.Verdict));
        Assert.Equal(new HwLoad(86, 97), g.Gpu); // 70 % at 97, 30 % at 60
        Assert.Equal(new HwLoad(55, 59), g.Ram);
        Assert.Equal((100, "excellent"), (g.Score, g.Rating));

        // Frozen: more play changes nothing.
        Assert.False(t.Add("worldoftanks", "World of Tanks", 144, Sample(gpu: 99), 1, Frames(30), Now));
        Assert.Equal(144.0, t.Results()[0].AvgFps);

        // "Test again": dropped, measured anew next time.
        Assert.True(t.Remove("worldoftanks"));
        Assert.True(t.NeedsMeasuring("worldoftanks"));
    }

    [Fact]
    public void Stutter_shows_in_the_1_percent_low_and_the_score()
    {
        var t = new GameTests();
        for (var s = 0; s < 60; s++) t.Add("cs2", "Counter-Strike 2", 144, Sample(97), 1, Frames(144, hitchMs: 40), Now);
        var g = t.Results()[0];
        Assert.Equal("testing", g.State);
        Assert.Null(g.Verdict); // only once the test is done
        Assert.InRange(g.LowFps!.Value, 24, 26); // every 100th frame took 40 ms
        Assert.InRange(g.AvgFps!.Value, 125, 140);
        Assert.InRange(g.Score!.Value, 65, 70); // nearly full marks for the rate, none for smoothness
    }

    [Theory]
    [InlineData(144, 130, 144, 100)]   // matches a 144 Hz monitor, smooth
    [InlineData(60, 50, 60, 100)]      // 60 Hz monitor: 60 FPS is all it shows
    [InlineData(300, 250, 60, 100)]    // nothing to gain beyond the monitor
    [InlineData(60, 50, 144, 61)]      // 60 FPS on a 144 Hz monitor
    [InlineData(30, 25, 60, 30)]       // 30 FPS: no points for the rate
    public void Fps_are_scored_against_the_monitor(double avg, double low, int hz, int expected)
    {
        Assert.Equal(expected, GameTests.Score(avg, low, hz).Score);
    }

    [Fact]
    public void Without_frames_there_is_no_fps_and_no_score()
    {
        var t = new GameTests();
        for (var s = 0; s < 60; s++) t.Add("doom", "DOOM Eternal", 165, Sample(97), 1, [], Now); // Vulkan: no frames counted
        var g = t.Results()[0];
        Assert.Equal((null, null, null), (g.AvgFps, g.Score, g.Rating));
        Assert.Equal(new HwLoad(97, 97), g.Gpu);
    }

    [Fact]
    public void Results_survive_a_round_trip_and_finished_tests_become_advice()
    {
        var t = new GameTests();
        for (var s = 0; s < 20 * 60; s++) t.Add("cs2", "Counter-Strike 2", 240, Sample(70, core: 99), 1, Frames(300), Now);
        for (var s = 0; s < 120; s++) t.Add("short", "Short Game", 60, Sample(97), 1, Frames(60), Now.AddHours(1));

        var copy = GameTests.Parse(t.Serialize());
        var games = copy.Results();
        Assert.Equal(["short", "cs2"], games.Select(g => g.Id));
        Assert.Equal(("done", "cpu"), (games[1].State, games[1].Verdict));
        Assert.Equal(GameTests.Parse("not json").Results(), []);

        var r = HardwareAdvisor.Build(HardwareAdvisorTests.Pc(), null, null, null, Now, games);
        var advice = Assert.Single(r.Findings, f => f.Id == "game.limit"); // the unfinished test gives none
        Assert.Equal((HwSeverity.Info, "The processor holds back Counter-Strike 2"), (advice.Severity, advice.Title));
        Assert.Equal(100, r.Score); // advice, not faults
    }

    [Theory]
    [InlineData("cs2", true)]
    [InlineData("rocketleague", true)]
    [InlineData("Cs2", false)]
    [InlineData("../x", false)]
    [InlineData("", false)]
    public void Game_ids_are_plain_executable_names(string id, bool valid)
    {
        Assert.Equal(valid, GameTests.IsValidId(id));
    }

    [Fact]
    public void Screenshot_tools_stored_as_games_are_forgotten()
    {
        var t = new GameTests();
        t.Add("snippingtool", "Snipping Tool", 165, Sample(95), 1, Frames(60), Now); // an older version measured it
        t.Add("worldoftanks", "World of Tanks", 165, Sample(95), 1, Frames(160), Now);
        Assert.Equal(["worldoftanks"], GameTests.Parse(t.Serialize()).Results().Select(g => g.Id));
        Assert.True(NonGames.Contains("snippingtool"));
        Assert.False(NonGames.Contains("worldoftanks"));
    }
}
