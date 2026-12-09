using System.Net;
using DexPanel.Agent;
using DexPanel.Agent.Configuration;
using DexPanel.Agent.Endpoints;
using DexPanel.Agent.Networking;
using DexPanel.Agent.Security;
using DexPanel.Agent.Telemetry;
using DexPanel.Monitoring.Hardware;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DexPanel.Agent.WebSockets;

// Anything unexpected during start-up must be visible even when running as a service.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    StartupLog.Fatal($"DexPanel Agent crashed: {e.ExceptionObject}");

// ── Command line ──
string configPath = AgentConfigStore.DefaultPath;
var regenerateToken = false;
var showPairingOnly = false;
var dumpSensors = false;
int? fpsPid = null;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--config" when i + 1 < args.Length: configPath = Path.GetFullPath(args[++i]); break;
        case "--regenerate-token": regenerateToken = true; break;
        case "--show-pairing": showPairingOnly = true; break;
        case "--dump-sensors": dumpSensors = true; break;
        case "--fps" when i + 1 < args.Length && int.TryParse(args[i + 1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var pid) && pid > 0:
            fpsPid = pid;
            i++;
            break;
        case "--help" or "-h" or "/?":
            Console.WriteLine("""
                DexPanel Agent

                  --config <path>       Use this configuration file (default: %ProgramData%\DexPanel\agent.json)
                  --regenerate-token    Create a new pairing token (existing phones must pair again)
                  --show-pairing        Print the pairing URL and exit
                  --dump-sensors        List every hardware sensor and how DexPanel maps it, then exit
                                        (run as administrator to see CPU temperature, clocks and power)
                  --fps <process id>    Count a running game's frames for 10 seconds (as administrator)
                """);
            return 0;
        default:
            Console.Error.WriteLine($"Unknown argument '{args[i]}'. Use --help.");
            return 2;
    }
}

if (dumpSensors)
{
    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("--dump-sensors is only available on Windows.");
        return 1;
    }
    Console.WriteLine(LhmHardwareSensors.DumpAll(SensorEnvironmentProbe.Detect()));
    return 0;
}

if (fpsPid is { } fpsTarget)
{
    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("--fps is only available on Windows.");
        return 1;
    }
    return DexPanel.Agent.Hardware.FrameCounter.Measure(fpsTarget, 10, Console.Out);
}

// ── Configuration ──
AgentOptions options;
IPAddress bindAddress;
try
{
    var (loaded, created, tokenGenerated) = AgentConfigStore.LoadOrCreate(configPath, regenerateToken);
    options = loaded;
    if (created) Console.WriteLine($"Created configuration: {configPath}");
    if (tokenGenerated) Console.WriteLine("Generated a new pairing token.");
    bindAddress = await WaitForBindAddressAsync(options.BindAddress);
}
catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
{
    StartupLog.Fatal($"DexPanel Agent cannot start ({ex.GetType().Name}, running as {Environment.UserName}): {ex.Message}");
    return 1;
}

// ── Certificates (HTTPS) ──
var certDir = Path.Combine(Path.GetDirectoryName(configPath) ?? AppContext.BaseDirectory, "certs");
CertificateManager.Result certs;
try
{
    certs = new CertificateManager(certDir).Ensure(bindAddress, Environment.MachineName);
    if (certs.CaCreated) Console.WriteLine($"Created a new local root certificate: {Path.Combine(certDir, "ca.cer")} (install it on the iPhone once).");
    else if (certs.LeafIssued) Console.WriteLine("Issued a new HTTPS certificate for " + bindAddress + ".");
}
catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
{
    StartupLog.Fatal($"DexPanel Agent cannot create its HTTPS certificate in {certDir}: {ex.Message}");
    return 1;
}
using var serverCertificate = certs.ServerCertificate;
var caFingerprint = SetupEndpoints.FormatFingerprint(X509CertificateLoader.LoadCertificateFromFile(Path.Combine(certDir, "ca.cer")));

var pairingUrl = $"https://{bindAddress}:{options.HttpsPort}/#pair={options.PairingToken}";
var setupUrl = $"http://{bindAddress}:{options.Port}/setup";
if (showPairingOnly)
{
    Console.WriteLine($"Setup (first time): {setupUrl}");
    Console.WriteLine($"Pairing code:       {AgentConfigStore.FormatToken(options.PairingToken)}");
    Console.WriteLine($"Pairing link:       {pairingUrl}");
    return 0;
}

// ── Host ──
var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
{
    Args = [],
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = "wwwroot",
});

// Runs as a Windows Service when started by the Service Control Manager; a no-op in a console.
builder.Services.AddWindowsService(o => o.ServiceName = "DexPanel");

var minLevel = Enum.Parse<LogLevel>(options.LogLevel, ignoreCase: true);
builder.Logging.ClearProviders();
builder.Logging.SetMinimumLevel(minLevel);
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Logging.AddSimpleConsole(o =>
{
    o.SingleLine = true;
    o.TimestampFormat = "HH:mm:ss ";
});
if (OperatingSystem.IsWindows())
{
    // Warnings and errors only: no log files, no disk churn.
    builder.Logging.AddEventLog(s =>
    {
        if (!OperatingSystem.IsWindows()) return;
        s.Filter = (_, level) => level >= LogLevel.Warning;
        // install.ps1 registers the "DexPanel" event source; otherwise use the default one.
        try
        {
            if (System.Diagnostics.EventLog.SourceExists("DexPanel")) s.SourceName = "DexPanel";
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or InvalidOperationException) { }
    });
}

builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.Limits.MaxRequestBodySize = 16 * 1024;
    k.Limits.MaxRequestHeadersTotalSize = 16 * 1024;
    // Single explicit address; never 0.0.0.0. HTTP for setup (and dev), HTTPS for the dashboard.
    k.Listen(bindAddress, options.Port);
    k.Listen(bindAddress, options.HttpsPort, l => l.UseHttps(serverCertificate));
});

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(new TokenValidator(options.PairingToken));
builder.Services.AddSingleton<AuthAttemptLimiter>();
builder.Services.AddSingleton<AgentRuntime>();
builder.Services.AddSingleton<ConnectionManager>();
builder.Services.AddSingleton<WebSocketEndpoint>();
builder.Services.AddHostedService<HeartbeatService>();
builder.Services.AddSingleton<TelemetryState>();
builder.Services.AddSingleton(new DashboardConfigFile(
    Path.Combine(Path.GetDirectoryName(configPath) ?? AppContext.BaseDirectory, "dashboard.json")));
builder.Services.AddHostedService(sp => new BindAddressWatchdog(
    bindAddress, sp.GetRequiredService<IHostApplicationLifetime>(), sp.GetRequiredService<ILogger<BindAddressWatchdog>>()));
var dataDir = Path.GetDirectoryName(configPath) ?? AppContext.BaseDirectory;
builder.Services.AddSingleton(new DexPanel.Agent.Hardware.PowerPeaks(Path.Combine(dataDir, "power-peaks.txt")));
builder.Services.AddSingleton(sp => new DexPanel.Agent.Hardware.GameTracker(Path.Combine(dataDir, "games.json"),
    OperatingSystem.IsWindows()
        ? new DexPanel.Agent.Hardware.FrameCounter(m => Log.HardwareReportPart(sp.GetRequiredService<ILogger<DexPanel.Agent.Hardware.GameTracker>>(), "game FPS", m))
        : new DexPanel.Agent.Hardware.NoFrames(),
    Path.Combine(dataDir, "game-testing.on")));
builder.Services.AddSingleton(sp => new DexPanel.Agent.Hardware.HardwareReportService(
    sp.GetRequiredService<DexPanel.Agent.Hardware.PowerPeaks>(), sp.GetRequiredService<DexPanel.Agent.Hardware.GameTracker>(), Path.Combine(dataDir, "psu.txt"),
    sp.GetRequiredService<ILogger<DexPanel.Agent.Hardware.HardwareReportService>>()));
builder.Services.AddHostedService<TelemetryService>();
builder.Services.AddSingleton(sp => new DexPanel.Contracts.AgentInfo(
    sp.GetRequiredService<AgentRuntime>().Version, AgentConfigStore.FormatToken(options.PairingToken), setupUrl, pairingUrl, $"https://{bindAddress}:{options.HttpsPort}"));
builder.Services.AddSingleton<DexPanel.Agent.Media.MediaHub>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DexPanel.Agent.Media.MediaHub>());

var app = builder.Build();

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h.ContentSecurityPolicy =
        "default-src 'self'; connect-src 'self'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";
    if (ctx.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
    await next(ctx);
});

// HTTPS-only: plain HTTP serves just the setup page, the public CA certificate and health.
if (options.RequireHttps)
{
    app.Use(async (ctx, next) =>
    {
        var path = ctx.Request.Path;
        if (ctx.Request.IsHttps || path == "/setup" || path == "/ca.cer" || path == "/api/health")
        {
            await next(ctx);
            return;
        }
        if (ctx.WebSockets.IsWebSocketRequest || path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden; // never over plain HTTP
            return;
        }
        // The browser keeps the #pair=… fragment across this redirect.
        ctx.Response.Redirect($"https://{bindAddress}:{options.HttpsPort}{path}{ctx.Request.QueryString}", permanent: false, preserveMethod: true);
    });
}

app.UseWebSockets();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapDexPanelApi();
app.MapSetup(new SetupEndpoints.SetupInfo(Path.Combine(certDir, "ca.cer"), caFingerprint, bindAddress, options.HttpsPort));
app.MapFallbackToFile("index.html");

var log = app.Services.GetRequiredService<ILogger<AgentRuntime>>();
app.Lifetime.ApplicationStopping.Register(() => app.Services.GetRequiredService<ConnectionManager>().CloseAll());
app.Lifetime.ApplicationStarted.Register(() =>
{
    Log.Listening(log, app.Services.GetRequiredService<AgentRuntime>().Version, bindAddress.ToString(), options.HttpsPort);
    // Printed to the console only, never to the event log.
    Console.WriteLine();
    Console.WriteLine("  1. First time on this iPhone: open the setup page and trust the certificate:");
    Console.WriteLine($"     {setupUrl}");
    Console.WriteLine("  2. Then pair by opening this URL in Safari:");
    Console.WriteLine($"     {pairingUrl}");
    Console.WriteLine($"     or open https://{bindAddress}:{options.HttpsPort} and enter the code {AgentConfigStore.FormatToken(options.PairingToken)}");
    Console.WriteLine();
});

try
{
    await app.RunAsync();
    return Environment.ExitCode;
}
catch (IOException ex)
{
    // Usually: another program (or a second DexPanel) already uses the port.
    Log.ListenFailed(log, bindAddress.ToString(), options.Port, ex.Message);
    StartupLog.Fatal($"DexPanel Agent could not listen on {bindAddress} ports {options.Port}/{options.HttpsPort}: {ex.Message}");
    return 1;
}

// At boot (service start) Wi-Fi/Ethernet may not be up yet: with "auto", wait for the LAN
// instead of failing. Invalid explicit addresses still fail immediately.
static async Task<IPAddress> WaitForBindAddressAsync(string configured)
{
    var announced = false;
    while (true)
    {
        try
        {
            return BindAddressResolver.Resolve(configured);
        }
        catch (InvalidOperationException ex) when (string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase))
        {
            if (!announced)
            {
                Console.WriteLine($"{ex.Message} Waiting for the network…");
                announced = true;
            }
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
    }
}
