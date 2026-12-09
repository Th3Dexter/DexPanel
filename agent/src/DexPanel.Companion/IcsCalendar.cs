using DexPanel.Contracts;
using Ical.Net;
using Ical.Net.DataTypes;

namespace DexPanel.Companion;

/// <summary>
/// Turns an iCal file (.ics, what Google Calendar, Outlook and iCloud publish as a calendar link)
/// into the events of a time window, recurring events expanded. Pure code, also tested.
/// </summary>
internal static class IcsCalendar
{
    public const int MaxPerCalendar = 400;

    /// <param name="calendarIndex">Which calendar (keeps ids unique across calendars).</param>
    public static List<CalendarEvent> Events(string ics, DateTime fromUtc, DateTime toUtc, int calendarIndex, string? name, string? color)
    {
        var cal = Ical.Net.Calendar.Load(ics);
        var result = new List<CalendarEvent>();
        if (cal is null) return result;

        foreach (var occ in cal.GetOccurrences<Ical.Net.CalendarComponents.CalendarEvent>(new CalDateTime(fromUtc, "UTC")).TakeWhileBefore(new CalDateTime(toUtc, "UTC")))
        {
            if (occ.Source is not Ical.Net.CalendarComponents.CalendarEvent ev) continue;
            if (string.Equals(ev.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;

            var start = occ.Period.StartTime;
            var allDay = !start.HasTime;
            long startMs, endMs;
            if (allDay)
            {
                // A date, not a moment: the day in this PC's time zone.
                var d0 = new DateTime(start.Year, start.Month, start.Day, 0, 0, 0, DateTimeKind.Local);
                var end = occ.Period.EffectiveEndTime;
                var d1 = end is not null ? new DateTime(end.Year, end.Month, end.Day, 0, 0, 0, DateTimeKind.Local) : d0.AddDays(1);
                if (d1 <= d0) d1 = d0.AddDays(1);
                startMs = new DateTimeOffset(d0).ToUnixTimeMilliseconds();
                endMs = new DateTimeOffset(d1).ToUnixTimeMilliseconds();
            }
            else
            {
                startMs = new DateTimeOffset(start.AsUtc).ToUnixTimeMilliseconds();
                var end = occ.Period.EffectiveEndTime;
                endMs = end is not null ? new DateTimeOffset(end.AsUtc).ToUnixTimeMilliseconds() : startMs;
                if (endMs < startMs) endMs = startMs;
            }

            var id = $"c{calendarIndex}-{Hash((ev.Uid ?? ev.Summary ?? "") + "|" + startMs)}";
            result.Add(new CalendarEvent(id, string.IsNullOrWhiteSpace(ev.Summary) ? "(no title)" : ev.Summary.Trim(), startMs, endMs, allDay,
                string.IsNullOrWhiteSpace(ev.Location) ? null : ev.Location.Trim(), name, color));
            if (result.Count >= MaxPerCalendar) break;
        }
        return result;
    }

    /// <summary>webcal:// links are plain https underneath.</summary>
    public static Uri? Normalize(string url)
    {
        url = url.Trim();
        if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[9..];
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "https" or "http" ? u : null;
    }

    private static string Hash(string s) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s)).AsSpan(0, 6));
}
