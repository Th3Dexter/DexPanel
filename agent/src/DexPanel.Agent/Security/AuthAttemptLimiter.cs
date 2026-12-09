using System.Net;

namespace DexPanel.Agent.Security;

/// <summary>
/// Brute-force guard for the short pairing code. Counts failed authentications in a sliding
/// window, per client address and in total. While a limit is reached, attempts are refused
/// without checking the token at all, so guessing gains nothing. A success clears that address.
/// </summary>
/// <remarks>
/// Per address: 5 failures / 10 min. All addresses together: 30 failures / 10 min (covers an
/// attacker that changes its LAN address). Worst case ≈ 4 300 guesses a day against 31^8 codes.
/// </remarks>
public sealed class AuthAttemptLimiter(TimeProvider time)
{
    public const int MaxFailuresPerAddress = 5;
    public const int MaxFailuresTotal = 30;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private const int MaxTrackedAddresses = 1024;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _byAddress = new(StringComparer.Ordinal);
    private readonly Queue<DateTimeOffset> _all = new();

    public AuthAttemptLimiter() : this(TimeProvider.System) { }

    /// <summary>True when this address may not try now; <paramref name="retryAfter"/> says for how long.</summary>
    public bool IsLimited(IPAddress? address, out TimeSpan retryAfter)
    {
        var now = time.GetUtcNow();
        lock (_lock)
        {
            Trim(_all, now);
            var wait = TimeSpan.Zero;
            if (_all.Count >= MaxFailuresTotal) wait = _all.Peek() + Window - now;
            if (_byAddress.TryGetValue(Key(address), out var q))
            {
                Trim(q, now);
                if (q.Count >= MaxFailuresPerAddress)
                {
                    var w = q.Peek() + Window - now;
                    if (w > wait) wait = w;
                }
            }
            retryAfter = wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
            return retryAfter > TimeSpan.Zero;
        }
    }

    public void RecordFailure(IPAddress? address)
    {
        var now = time.GetUtcNow();
        lock (_lock)
        {
            var key = Key(address);
            if (!_byAddress.TryGetValue(key, out var q))
            {
                if (_byAddress.Count >= MaxTrackedAddresses) Prune(now);
                _byAddress[key] = q = new Queue<DateTimeOffset>();
            }
            q.Enqueue(now);
            _all.Enqueue(now);
        }
    }

    public void RecordSuccess(IPAddress? address)
    {
        lock (_lock) _byAddress.Remove(Key(address));
    }

    private static string Key(IPAddress? a) => (a?.IsIPv4MappedToIPv6 == true ? a.MapToIPv4() : a)?.ToString() ?? "unknown";

    private static void Trim(Queue<DateTimeOffset> q, DateTimeOffset now)
    {
        while (q.Count > 0 && q.Peek() + Window <= now) q.Dequeue();
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var (k, q) in _byAddress.ToArray())
        {
            Trim(q, now);
            if (q.Count == 0) _byAddress.Remove(k);
        }
        if (_byAddress.Count >= MaxTrackedAddresses) _byAddress.Clear(); // the global limit still applies
    }
}
