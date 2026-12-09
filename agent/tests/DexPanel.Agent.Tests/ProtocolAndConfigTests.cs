using System.Net;
using System.Text;
using DexPanel.Agent.Configuration;
using DexPanel.Agent.Networking;
using DexPanel.Agent.Security;
using DexPanel.Agent.WebSockets;
using DexPanel.Contracts;

namespace DexPanel.Agent.Tests;

public class ClientMessageParserTests
{
    private static ClientMessageParser.Result Parse(string json) => ClientMessageParser.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Parses_auth()
    {
        var r = Parse("""{"v":1,"type":"auth","token":"abc","clientId":"client-123"}""");
        var auth = Assert.IsType<AuthClientMessage>(r.Message);
        Assert.Equal("abc", auth.Token);
        Assert.Equal("client-123", auth.ClientId);
    }

    [Fact]
    public void Parses_pong()
    {
        var r = Parse("""{"v":1,"type":"pong","ts":1764602400000}""");
        Assert.Equal(1764602400000, Assert.IsType<PongClientMessage>(r.Message).Ts);
    }

    [Theory]
    [InlineData("", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("[]", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("not json", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("""{"v":2,"type":"pong","ts":1}""", Protocol.ErrorCodes.UnsupportedVersion)]
    [InlineData("""{"type":"pong","ts":1}""", Protocol.ErrorCodes.UnsupportedVersion)]
    [InlineData("""{"v":1,"type":"exec","cmd":"x"}""", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("""{"v":1,"type":"pong","ts":1,"extra":true}""", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("""{"v":1,"type":"pong","ts":1,"ts":2}""", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("""{"v":1,"type":"pong","ts":"1"}""", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("""{"v":1,"type":"auth","token":"t"}""", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("""{"v":1,"type":"auth","token":"t","clientId":"has space!"}""", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("""{"v":1,"type":"pong","ts":1} {}""", Protocol.ErrorCodes.InvalidMessage)]
    [InlineData("""{"v":1,"type":"pong","ts":{"nested":1}}""", Protocol.ErrorCodes.InvalidMessage)]
    public void Rejects_invalid_messages(string json, string expectedCode)
    {
        var r = Parse(json);
        Assert.False(r.Ok);
        Assert.Equal(expectedCode, r.ErrorCode);
    }

    [Fact]
    public void Rejects_oversized_messages()
    {
        var big = new byte[Protocol.MaxClientMessageBytes + 1];
        Assert.False(ClientMessageParser.Parse(big).Ok);
    }
}

public class ConfigTests
{
    private static AgentOptions Valid() => new() { PairingToken = AgentConfigStore.GenerateToken() };

    [Fact]
    public void Default_options_with_token_are_valid() => Assert.Empty(AgentConfigStore.Validate(Valid()));

    [Theory]
    [InlineData("1.1.1.1", true)]
    [InlineData("", true)]
    [InlineData("dns.google", true)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("1.1.1.1; calc", false)]
    [InlineData("host/../x", false)]
    public void Ping_target_must_be_an_address_or_host_name(string target, bool ok)
    {
        var o = Valid();
        o.PingTarget = target;
        Assert.Equal(ok, AgentConfigStore.Validate(o).Count == 0);
    }

    [Fact]
    public void Generated_tokens_are_8_char_codes_without_lookalikes_and_unique()
    {
        var a = AgentConfigStore.GenerateToken();
        Assert.Equal(8, a.Length);
        Assert.Matches("^[2-9A-HJKMNP-Z]{8}$", a);
        Assert.NotEqual(a, AgentConfigStore.GenerateToken());
        Assert.Equal($"{a[..4]}-{a[4..]}", AgentConfigStore.FormatToken(a));
    }

    [Fact]
    public void Old_long_token_is_replaced_by_a_short_code()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "agent.json");
            File.WriteAllText(path, """{"pairingToken":"TtaHjdcoILs-6oh2s_Z4k_IXdkAyY6aZynf4JTN7AIs"}""");
            var (o, _, generated) = AgentConfigStore.LoadOrCreate(path, regenerateToken: false);
            Assert.True(generated);
            Assert.True(AgentConfigStore.IsWellFormedToken(o.PairingToken));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Rejects_out_of_range_values()
    {
        var o = Valid();
        o.Port = 80;
        o.Intervals.HardwareMs = 10;
        o.MaxClients = 0;
        o.LogLevel = "Loud";
        o.PairingToken = "short";
        Assert.Equal(5, AgentConfigStore.Validate(o).Count);
    }

    [Fact]
    public void Creates_config_with_token_then_reloads_it()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dexpanel-test-{Guid.NewGuid():N}.json");
        try
        {
            var (first, created, generated) = AgentConfigStore.LoadOrCreate(path, regenerateToken: false);
            Assert.True(created);
            Assert.True(generated);

            var (second, created2, generated2) = AgentConfigStore.LoadOrCreate(path, regenerateToken: false);
            Assert.False(created2);
            Assert.False(generated2);
            Assert.Equal(first.PairingToken, second.PairingToken);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Unknown_config_keys_are_rejected()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dexpanel-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "port": 8420, "prot": 9000 }""");
            Assert.ThrowsAny<System.Text.Json.JsonException>(() => AgentConfigStore.LoadOrCreate(path, false));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class SecurityTests
{
    [Theory]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.16.1.1", true)]
    [InlineData("172.31.255.1", true)]
    [InlineData("192.168.1.50", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("100.64.0.1", false)]
    public void Only_loopback_and_private_addresses_are_allowed(string ip, bool allowed) =>
        Assert.Equal(allowed, BindAddressResolver.IsAllowed(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("8.8.8.8")]
    [InlineData("::")]
    [InlineData("not-an-ip")]
    public void Resolver_refuses_wildcard_public_and_invalid_addresses(string configured) =>
        Assert.Throws<InvalidOperationException>(() => BindAddressResolver.Resolve(configured));

    [Fact]
    public void Token_validation()
    {
        var token = AgentConfigStore.GenerateToken();
        var v = new TokenValidator(token);
        Assert.True(v.IsValid(token));
        Assert.True(v.IsValid(AgentConfigStore.FormatToken(token).ToLowerInvariant())); // typed as "abcd-2345"
        Assert.True(v.IsValid(" " + token[..4] + " " + token[4..]));
        Assert.False(v.IsValid(token[..^1]));
        Assert.False(v.IsValid(null));
        Assert.False(v.IsValid(""));
        Assert.True(v.IsValidBearer($"Bearer {token}"));
        Assert.False(v.IsValidBearer(token));
        Assert.False(v.IsValidBearer("Basic abc"));
    }

    [Fact]
    public void Limiter_locks_an_address_after_five_failures_and_releases_after_the_window()
    {
        var time = new ManualTime();
        var limiter = new AuthAttemptLimiter(time);
        var a = System.Net.IPAddress.Parse("192.168.1.50");
        var b = System.Net.IPAddress.Parse("192.168.1.51");

        for (var i = 0; i < AuthAttemptLimiter.MaxFailuresPerAddress; i++)
        {
            Assert.False(limiter.IsLimited(a, out _));
            limiter.RecordFailure(a);
        }
        Assert.True(limiter.IsLimited(a, out var wait));
        Assert.True(wait > TimeSpan.Zero && wait <= AuthAttemptLimiter.Window);
        Assert.False(limiter.IsLimited(b, out _)); // other devices are unaffected

        time.Advance(AuthAttemptLimiter.Window);
        Assert.False(limiter.IsLimited(a, out _));
    }

    [Fact]
    public void Limiter_has_a_global_cap_and_success_clears_an_address()
    {
        var time = new ManualTime();
        var limiter = new AuthAttemptLimiter(time);
        for (var i = 0; i < AuthAttemptLimiter.MaxFailuresTotal; i++)
            limiter.RecordFailure(System.Net.IPAddress.Parse($"10.0.{i / 200}.{i % 200 + 1}"));
        Assert.True(limiter.IsLimited(System.Net.IPAddress.Parse("10.9.9.9"), out _));

        var fresh = new AuthAttemptLimiter(time);
        var c = System.Net.IPAddress.Parse("192.168.1.60");
        for (var i = 0; i < AuthAttemptLimiter.MaxFailuresPerAddress - 1; i++) fresh.RecordFailure(c);
        fresh.RecordSuccess(c);
        fresh.RecordFailure(c);
        Assert.False(fresh.IsLimited(c, out _));
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
