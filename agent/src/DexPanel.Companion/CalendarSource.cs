using DexPanel.Contracts;

namespace DexPanel.Companion;

/// <summary>
/// Downloads the calendars set in the DexPanel app (iCal links) every 15 minutes, and right away
/// when the list changes, and turns them into the events around the current month. A failed
/// download keeps the last good copy.
/// </summary>
internal sealed class CalendarSource : IDisposable
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(15);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly Dictionary<string, string> _lastGood = new(StringComparer.Ordinal); // url → ics
    private DateTime _fileTime = DateTime.MinValue;
    private DateTime _nextFetch = DateTime.MinValue;
    private List<CalendarFile.Link> _links = [];
    private CalendarMessage _message = new(Protocol.SchemaVersion, MediaProtocol.Calendar, false, []);

    public CalendarSource() => _http.DefaultRequestHeaders.UserAgent.ParseAdd("DexPanel/1.0");

    public CalendarMessage Message => _message;

    /// <summary>Refreshes when due or when calendars.json changed; returns true when the events changed.</summary>
    public async Task<bool> RefreshAsync(CancellationToken ct)
    {
        var fileTime = File.Exists(CalendarFile.FilePath) ? File.GetLastWriteTimeUtc(CalendarFile.FilePath) : DateTime.MinValue;
        var listChanged = fileTime != _fileTime;
        if (!listChanged && DateTime.UtcNow < _nextFetch) return false;
        _fileTime = fileTime;
        if (listChanged) _links = CalendarFile.Load();
        _nextFetch = DateTime.UtcNow + RefreshEvery;

        // The previous month to the end of the next one: what the phone's month view can show.
        var now = DateTime.Now;
        var from = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Local).AddMonths(-1).AddDays(-7).ToUniversalTime();
        var to = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Local).AddMonths(2).AddDays(7).ToUniversalTime();

        var events = new List<CalendarEvent>();
        for (var i = 0; i < _links.Count; i++)
        {
            var link = _links[i];
            if (IcsCalendar.Normalize(link.Url) is not { } uri) continue;
            var ics = await DownloadAsync(uri, ct).ConfigureAwait(false);
            if (ics is null) continue;
            try
            {
                events.AddRange(IcsCalendar.Events(ics, from, to, i, string.IsNullOrWhiteSpace(link.Name) ? null : link.Name.Trim(), link.Color));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                CompanionLog.Write($"Calendar '{link.Name}' could not be read", ex);
            }
        }

        var next = new CalendarMessage(Protocol.SchemaVersion, MediaProtocol.Calendar, _links.Count > 0, [.. events.OrderBy(e => e.Start)]);
        var changed = !SameEvents(next, _message);
        _message = next;
        return changed;
    }

    private async Task<string?> DownloadAsync(Uri uri, CancellationToken ct)
    {
        var key = uri.ToString();
        try
        {
            using var response = await _http.GetAsync(uri, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            {
                CompanionLog.Write($"Calendar link {uri.Host} did not return a calendar (is it the iCal / .ics address?)");
                return _lastGood.GetValueOrDefault(key);
            }
            _lastGood[key] = text;
            return text;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            CompanionLog.Write($"Calendar download from {uri.Host} failed: {ex.Message}");
            return _lastGood.GetValueOrDefault(key);
        }
    }

    private static bool SameEvents(CalendarMessage a, CalendarMessage b) =>
        a.Configured == b.Configured && a.Events.SequenceEqual(b.Events);

    /// <summary>Fetch again on the next refresh (e.g. a new day began).</summary>
    public void Invalidate() => _nextFetch = DateTime.MinValue;

    public void Dispose() => _http.Dispose();
}
