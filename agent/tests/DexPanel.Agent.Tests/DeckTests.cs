using System.Text;
using DexPanel.Agent.Media;
using DexPanel.Agent.WebSockets;
using DexPanel.Companion;
using DexPanel.Contracts;

namespace DexPanel.Agent.Tests;

public class DeckTests
{
    [Theory]
    [InlineData("Win+Shift+S", new ushort[] { 0x5B, 0x10, 0x53 })]
    [InlineData("ctrl + shift + m", new ushort[] { 0x11, 0x10, 0x4D })]
    [InlineData("Alt+F4", new ushort[] { 0x12, 0x73 })]
    [InlineData("F13", new ushort[] { 0x7C })]
    [InlineData("MediaPlayPause", new ushort[] { 0xB3 })]
    [InlineData("Shift+Ctrl+7", new ushort[] { 0x10, 0x11, 0x37 })]
    public void Parses_key_chords(string chord, ushort[] expected) =>
        Assert.Equal(expected, KeyChord.Parse(chord)!.Select(k => k.Vk));

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Ctrl+A")]      // repeated modifier
    [InlineData("A+B")]              // two main keys
    [InlineData("Hyper+A")]          // unknown name
    [InlineData("F25")]
    public void Rejects_bad_chords(string chord) => Assert.Null(KeyChord.Parse(chord));

    [Fact]
    public void Default_deck_file_is_valid()
    {
        var parsed = DeckFile.Parse(DeckFile.Default);
        Assert.Empty(parsed.Problems);
        Assert.Equal(["explorer", "taskmgr", "mic", "snip"], parsed.Buttons.Select(b => b.Id));
        Assert.True(DeckFile.IsFileIcon(parsed.Buttons[0].Icon));
        Assert.False(DeckFile.IsFileIcon(parsed.Buttons[2].Icon)); // "mic" is a built-in icon
    }

    [Fact]
    public void Bad_buttons_are_skipped_with_a_reason()
    {
        var parsed = DeckFile.Parse("""
            {
              // comments and trailing commas are fine
              "buttons": [
                { "id": "ok", "label": "OK", "action": { "type": "media", "key": "next" } },
                { "id": "ok", "label": "Twice", "action": { "type": "micMute" } },
                { "id": "Bad Id", "label": "x", "action": { "type": "micMute" } },
                { "id": "nolabel", "label": " ", "action": { "type": "micMute" } },
                { "id": "keys", "label": "Keys", "action": { "type": "keys", "keys": "Ctrl+Nope" } },
                { "id": "open", "label": "Open", "action": { "type": "open" } },
                { "id": "run", "label": "Run", "action": { "type": "shell", "target": "cmd" } },
                { "id": "color", "label": "C", "color": "red", "action": { "type": "micMute" } },
              ],
            }
            """);
        Assert.Equal(["ok"], parsed.Buttons.Select(b => b.Id));
        Assert.Equal(7, parsed.Problems.Count);
        Assert.Contains(parsed.Problems, p => p.Contains("unknown action type 'shell'", StringComparison.Ordinal));
        Assert.Single(DeckFile.Parse("not json").Problems);
    }

    [Fact]
    public void Phone_can_only_press_a_button_by_id()
    {
        static ClientMessageParser.Result P(string json) => ClientMessageParser.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Equal("discord", Assert.IsType<DeckPressClientMessage>(P("""{"v":1,"type":"deck","button":"discord"}""").Message).Button);
        Assert.False(P("""{"v":1,"type":"deck"}""").Ok);
        Assert.False(P("""{"v":1,"type":"deck","button":"C:\\Windows\\cmd.exe"}""").Ok);
        Assert.False(P("""{"v":1,"type":"deck","button":"discord","action":"next"}""").Ok);
        Assert.False(P("""{"v":1,"type":"media","action":"next","button":"discord"}""").Ok);
        Assert.False(P("""{"v":1,"type":"auth","token":"ABCD2345","clientId":"client-01","button":"x"}""").Ok);
    }

    [Fact]
    public void Hub_sanitizes_deck_from_companion()
    {
        var d = MediaHub.SanitizeDeck(new DeckMessage(7, "x",
        [
            new DeckButton("discord", "Discord", null, true, "#5865F2", null),
            new DeckButton("discord", "Again", null, false, null, null),
            new DeckButton("BAD", "Bad", null, false, null, null),
            new DeckButton("mic", new string('m', 50), "<script>", false, "javascript:", true),
        ]));
        Assert.Equal((1, "deck"), (d.V, d.Type));
        Assert.Equal(["discord", "mic"], d.Buttons.Select(b => b.Id));
        Assert.Equal(24, d.Buttons[1].Label.Length);
        Assert.Null(d.Buttons[1].Icon);
        Assert.Null(d.Buttons[1].Color);
        Assert.True(d.Buttons[1].Active);
    }
    [Fact]
    public void Editor_saves_a_file_that_reads_back_the_same()
    {
        var buttons = DeckFile.Parse(DeckFile.Default).Buttons;
        var written = DeckFile.Write(buttons);
        var again = DeckFile.Parse(written);
        Assert.Empty(again.Problems);
        Assert.Equal(buttons, again.Buttons);
        Assert.StartsWith("//", written, StringComparison.Ordinal);
        Assert.DoesNotContain("null", written, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("external", true)]
    [InlineData("extend", true)]
    [InlineData("clone", true)]
    [InlineData("internal", true)]
    [InlineData("mirror", false)]
    [InlineData(null, false)]
    public void Display_buttons_need_a_known_mode(string? mode, bool ok)
    {
        var b = new DeckFile.Button("d", "Display", null, null, new DeckFile.Action("display", Key: mode));
        Assert.Equal(ok, DeckFile.Problem(b, []) is null);
    }

    [Fact]
    public void Editor_keeps_buttons_with_mistakes()
    {
        const string json = """{ "buttons": [ { "id": "a", "label": "A", "action": { "type": "open" } }, null, { "id": "b", "label": "B" } ] }""";
        var all = DeckFile.Load(json)!;
        Assert.Equal(["a", "b"], all.Select(b => b.Id));
        Assert.NotNull(DeckFile.Problem(all[0], []));      // open without a target
        Assert.Equal("open", all[1].Action.Type);          // missing action filled in
        Assert.Null(DeckFile.Load("{ nope"));
    }

    [Theory]
    [InlineData("Task Manager", new string[0], "task-manager")]
    [InlineData("Discord", new[] { "discord" }, "discord-2")]
    [InlineData("Discord", new[] { "discord", "discord-2" }, "discord-3")]
    [InlineData("Čeština!", new string[0], "e-tina")]
    [InlineData("???", new string[0], "button")]
    public void New_ids_are_unique_slugs(string label, string[] taken, string expected) =>
        Assert.Equal(expected, DeckFile.NewId(label, taken));

    [Fact]
    public void Picture_key_is_kept_only_when_safe()
    {
        var d = MediaHub.SanitizeDeck(new DeckMessage(1, "deck",
        [
            new DeckButton("a", "A", null, true, null, null, "0a1b2c3d"),
            new DeckButton("b", "B", null, true, null, null, "../x"),
            new DeckButton("c", "C", "app", false, null, null, "0a1b2c3d"),
        ]));
        Assert.Equal(["0a1b2c3d", null, null], d.Buttons.Select(b => b.ImageKey));
    }
}
