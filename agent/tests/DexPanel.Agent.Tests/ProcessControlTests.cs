using System.Text;
using DexPanel.Agent.Media;
using DexPanel.Agent.WebSockets;
using DexPanel.Companion;
using DexPanel.Contracts;

namespace DexPanel.Agent.Tests;

public class ProcessControlTests
{
    private static ClientMessageParser.Result Parse(string json) => ClientMessageParser.Parse(Encoding.UTF8.GetBytes(json));

    [Theory]
    [InlineData("chrome")]
    [InlineData("Code - Insiders")]
    [InlineData("Discord")]
    [InlineData("steamwebhelper")]
    [InlineData("Notepad++")]
    public void End_process_accepts_process_names(string name)
    {
        var r = Parse($$"""{"v":1,"type":"endProcess","target":"{{name}}"}""");
        var m = Assert.IsType<EndProcessClientMessage>(r.Message);
        Assert.Equal(name, m.Name);
    }

    [Theory]
    [InlineData("""{"v":1,"type":"endProcess"}""")]
    [InlineData("""{"v":1,"type":"endProcess","target":""}""")]
    [InlineData("""{"v":1,"type":"endProcess","target":" chrome"}""")]
    [InlineData("""{"v":1,"type":"endProcess","target":"..\\cmd"}""")]
    [InlineData("""{"v":1,"type":"endProcess","target":"a;b"}""")]
    [InlineData("""{"v":1,"type":"endProcess","target":"chrome","button":"x"}""")]
    [InlineData("""{"v":1,"type":"endProcess","target":"chrome","volume":3}""")]
    [InlineData("""{"v":1,"type":"endProcess","target":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""")]
    public void End_process_rejects_anything_else(string json) => Assert.False(Parse(json).Ok);

    [Theory]
    [InlineData("lsass")]
    [InlineData("csrss")]
    [InlineData("SVCHOST")]
    [InlineData("explorer")]
    [InlineData("DexPanel.Agent")]
    [InlineData("DexPanel.Companion")]
    public void Windows_and_DexPanel_are_protected(string name) => Assert.True(ProcessRules.IsProtected(name));

    [Fact]
    public void Ordinary_apps_are_not_protected()
    {
        Assert.False(ProcessRules.IsProtected("chrome"));
        Assert.False(ProcessRules.IsProtected("Discord"));
    }

    [Fact]
    public void Hung_list_is_sanitized()
    {
        var m = MediaHub.SanitizeHung(new HungMessage(1, "hung",
        [
            new HungApp("chrome", "YouTube — Google Chrome", 10),
            new HungApp("CHROME", "duplicate", 11),
            new HungApp("bad\\name", "x", 12),
            new HungApp("game", new string('t', 300), 13),
        ]));
        Assert.Equal(MediaProtocol.Hung, m.Type);
        Assert.Equal(["chrome", "game"], m.Apps.Select(a => a.Name));
        Assert.True(m.Apps[1].Title.Length <= 80);
    }

    [Fact]
    public void Hardware_requests_are_parsed_strictly()
    {
        Assert.Equal(new HardwareRequestClientMessage(null, null), Parse("""{"v":1,"type":"hwRequest"}""").Message);
        Assert.Equal(new HardwareRequestClientMessage(true, null), Parse("""{"v":1,"type":"hwRequest","gameTesting":true}""").Message);
        Assert.Equal(new HardwareRequestClientMessage(null, "worldoftanks"), Parse("""{"v":1,"type":"hwRequest","target":"worldoftanks"}""").Message);
        Assert.False(Parse("""{"v":1,"type":"hwRequest","target":"../x"}""").Ok);
        Assert.False(Parse("""{"v":1,"type":"hwRequest","volume":3}""").Ok);
        Assert.False(Parse("""{"v":1,"type":"hwRequest","gameTesting":"yes"}""").Ok);
        Assert.False(Parse("""{"v":1,"type":"endProcess","target":"steam","gameTesting":true}""").Ok); // only on hwRequest
    }

    [Fact]
    public void Notification_dismiss_and_clear_are_parsed_strictly()
    {
        Assert.Equal("1a2b-1d9f3e", Assert.IsType<NotificationClientMessage>(Parse("""{"v":1,"type":"notification","action":"dismiss","target":"1a2b-1d9f3e"}""").Message).Id);
        Assert.Null(Assert.IsType<NotificationClientMessage>(Parse("""{"v":1,"type":"notification","action":"clear"}""").Message).Id);
        Assert.False(Parse("""{"v":1,"type":"notification","action":"dismiss"}""").Ok);
        Assert.False(Parse("""{"v":1,"type":"notification","action":"dismiss","target":"../x"}""").Ok);
        Assert.False(Parse("""{"v":1,"type":"notification","action":"dismiss","target":"ABC-1"}""").Ok);
        Assert.False(Parse("""{"v":1,"type":"notification","action":"clear","target":"1-2"}""").Ok);
        Assert.False(Parse("""{"v":1,"type":"notification","action":"delete","target":"1-2"}""").Ok);
        Assert.False(Parse("""{"v":1,"type":"notification","action":"clear","volume":1}""").Ok);
    }
}
