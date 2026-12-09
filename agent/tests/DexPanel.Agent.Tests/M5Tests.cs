using System.Net;
using System.Text;
using DexPanel.Agent.Configuration;
using DexPanel.Agent.Networking;

namespace DexPanel.Agent.Tests;

public class DashboardConfigFileTests
{
    [Fact]
    public void Accepts_an_object_and_strips_comments()
    {
        var (status, json, _) = DashboardConfigFile.Validate(Encoding.UTF8.GetBytes("""
            // defaults for the phone
            { "accent": "cyan", "oled": { "dimAfterSec": 30, }, }
            """));
        Assert.Equal(DashboardConfigFile.Status.Ok, status);
        Assert.Equal("""{"accent":"cyan","oled":{"dimAfterSec":30}}""", Encoding.UTF8.GetString(json!));
    }

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("\"text\"")]
    [InlineData("{ broken")]
    public void Rejects_non_objects_and_broken_json(string content)
    {
        var (status, json, error) = DashboardConfigFile.Validate(Encoding.UTF8.GetBytes(content));
        Assert.Equal(DashboardConfigFile.Status.Invalid, status);
        Assert.Null(json);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Missing_file_is_not_an_error()
    {
        var f = new DashboardConfigFile(Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid():N}.json"));
        Assert.Equal(DashboardConfigFile.Status.Missing, f.Read().Status);
    }

    [Fact]
    public void Oversized_file_is_rejected()
    {
        var path = Path.Combine(Path.GetTempPath(), $"big-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"x\":\"" + new string('a', DashboardConfigFile.MaxBytes) + "\"}");
            Assert.Equal(DashboardConfigFile.Status.Invalid, new DashboardConfigFile(path).Read().Status);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class BindAddressWatchdogTests
{
    [Fact]
    public void Detects_whether_an_address_is_assigned_to_this_machine()
    {
        Assert.True(BindAddressWatchdog.IsAssigned(IPAddress.Loopback));
        Assert.False(BindAddressWatchdog.IsAssigned(IPAddress.Parse("10.255.254.253")));
    }
}
