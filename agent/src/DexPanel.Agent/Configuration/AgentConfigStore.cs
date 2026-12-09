using System.Security.Cryptography;
using System.Text.Json;

namespace DexPanel.Agent.Configuration;

/// <summary>
/// Loads, validates and persists the agent configuration file.
/// Default location: %ProgramData%\DexPanel\agent.json (overridable with --config).
/// </summary>
public static class AgentConfigStore
{
    /// <summary>Pairing-code alphabet: digits and capitals without the look-alikes 0/O, 1/I/L.</summary>
    public const string TokenAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
    public const int TokenLength = 8;

    public static string DefaultPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "DexPanel", "agent.json");

    /// <summary>
    /// Loads the config, creating it with defaults on first run.
    /// Generates the pairing token when missing (or when <paramref name="regenerateToken"/> is set) and saves.
    /// </summary>
    public static (AgentOptions Options, bool Created, bool TokenGenerated) LoadOrCreate(string path, bool regenerateToken)
    {
        var created = false;
        AgentOptions options;

        if (File.Exists(path))
        {
            var json = File.ReadAllBytes(path);
            options = JsonSerializer.Deserialize(json, AgentOptionsJsonContext.Default.AgentOptions)
                      ?? throw new InvalidDataException($"Configuration file '{path}' is empty.");
        }
        else
        {
            options = new AgentOptions();
            created = true;
        }

        var tokenGenerated = false;
        options.PairingToken = NormalizeToken(options.PairingToken);
        // Also replaces tokens in an older format (e.g. the former 43-character ones).
        if (regenerateToken || !IsWellFormedToken(options.PairingToken))
        {
            options.PairingToken = GenerateToken();
            tokenGenerated = true;
        }

        var errors = Validate(options);
        if (errors.Count > 0)
            throw new InvalidDataException(
                $"Invalid configuration in '{path}':{Environment.NewLine} - " + string.Join(Environment.NewLine + " - ", errors));

        if (created || tokenGenerated)
            Save(path, options);

        return (options, created, tokenGenerated);
    }

    public static void Save(string path, AgentOptions options)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        // Write to a temp file then replace, so a crash never leaves a half-written config.
        var tmp = path + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp); // leftover from an interrupted save
        if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
            File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(options, AgentOptionsJsonContext.Default.AgentOptions));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// 8-character pairing code (31^8 ≈ 2^39.6). Short enough to type; brute force is stopped by
    /// <see cref="Security.AuthAttemptLimiter"/> (a few guesses per minute), not by length alone.
    /// </summary>
    public static string GenerateToken() =>
        new(RandomNumberGenerator.GetItems<char>(TokenAlphabet, TokenLength));

    /// <summary>Canonical form: upper case, without the dash/spaces people type ("abcd-2345" → "ABCD2345").</summary>
    public static string NormalizeToken(string? token) =>
        string.IsNullOrEmpty(token) ? "" : new string(token.Where(c => c is not ('-' or ' ')).Select(char.ToUpperInvariant).ToArray());

    public static bool IsWellFormedToken(string token) =>
        token.Length == TokenLength && token.All(c => TokenAlphabet.Contains(c, StringComparison.Ordinal));

    /// <summary>Display form "ABCD-2345".</summary>
    public static string FormatToken(string token) =>
        token.Length == TokenLength ? $"{token[..4]}-{token[4..]}" : token;

    public static List<string> Validate(AgentOptions o)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(o.BindAddress))
            errors.Add("bindAddress must be \"auto\" or an IPv4 address.");

        if (o.Port is < 1024 or > 65535)
            errors.Add("port must be between 1024 and 65535.");

        if (o.HttpsPort is < 1024 or > 65535)
            errors.Add("httpsPort must be between 1024 and 65535.");
        else if (o.HttpsPort == o.Port)
            errors.Add("httpsPort must differ from port.");

        if (!IsWellFormedToken(NormalizeToken(o.PairingToken)))
            errors.Add($"pairingToken must be {TokenLength} characters from {TokenAlphabet} (delete it to regenerate).");

        CheckInterval(errors, "intervals.hardwareMs", o.Intervals.HardwareMs);
        CheckInterval(errors, "intervals.systemMs", o.Intervals.SystemMs);
        CheckInterval(errors, "intervals.storageNetworkMs", o.Intervals.StorageNetworkMs);
        CheckInterval(errors, "intervals.processesMs", o.Intervals.ProcessesMs);

        if (o.PingTarget is null || o.PingTarget.Length > 253 || !o.PingTarget.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':'))
            errors.Add("pingTarget must be an IP address or host name (or \"\" for no internet ping).");

        if (o.HeartbeatIntervalSeconds is < 2 or > 60)
            errors.Add("heartbeatIntervalSeconds must be between 2 and 60.");

        if (o.MaxClients is < 1 or > 16)
            errors.Add("maxClients must be between 1 and 16.");

        if (!Enum.TryParse<LogLevel>(o.LogLevel, ignoreCase: true, out _))
            errors.Add("logLevel must be one of Trace, Debug, Information, Warning, Error, Critical, None.");

        return errors;
    }

    private static void CheckInterval(List<string> errors, string name, int value)
    {
        if (value is < 250 or > 60_000)
            errors.Add($"{name} must be between 250 and 60000.");
    }
}
