using DexPanel.Agent.Media;
using DexPanel.Companion;
using DexPanel.Contracts;

namespace DexPanel.Agent.Tests;

public class CalendarNotificationTests
{
    private const string Ics = """
        BEGIN:VCALENDAR
        VERSION:2.0
        PRODID:-//Test//EN
        BEGIN:VEVENT
        UID:standup@test
        DTSTART:20261201T080000Z
        DTEND:20261201T081500Z
        RRULE:FREQ=WEEKLY;BYDAY=TU;COUNT=4
        SUMMARY:Standup
        LOCATION:Room 1
        END:VEVENT
        BEGIN:VEVENT
        UID:holiday@test
        DTSTART;VALUE=DATE:20261224
        DTEND;VALUE=DATE:20261227
        SUMMARY:Christmas
        END:VEVENT
        BEGIN:VEVENT
        UID:cancelled@test
        DTSTART:20261210T100000Z
        DTEND:20261210T110000Z
        STATUS:CANCELLED
        SUMMARY:Gone
        END:VEVENT
        BEGIN:VEVENT
        UID:later@test
        DTSTART:20270301T100000Z
        DTEND:20270301T110000Z
        SUMMARY:Too late
        END:VEVENT
        END:VCALENDAR
        """;

    [Fact]
    public void Expands_recurring_events_in_the_window()
    {
        var from = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2027, 1, 31, 0, 0, 0, DateTimeKind.Utc);
        var events = IcsCalendar.Events(Ics, from, to, 0, "Work", "#0A84FF");

        var standups = events.Where(e => e.Title == "Standup").OrderBy(e => e.Start).ToList();
        Assert.Equal(4, standups.Count);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), standups[0].Start);
        Assert.Equal(15 * 60 * 1000, standups[0].End - standups[0].Start);
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), standups[3].Start);
        Assert.All(standups, e => Assert.Equal("Room 1", e.Location));
        Assert.Equal(4, standups.Select(e => e.Id).Distinct().Count());

        var xmas = Assert.Single(events, e => e.Title == "Christmas");
        Assert.True(xmas.AllDay);
        Assert.Equal(new DateTimeOffset(new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds(), xmas.Start);
        Assert.InRange(xmas.End - xmas.Start, 71 * 3_600_000L, 73 * 3_600_000L); // three days (DST-safe)

        Assert.DoesNotContain(events, e => e.Title is "Gone" or "Too late");
        Assert.All(events, e => Assert.True(MediaHub.SanitizeCalendar(new CalendarMessage(1, "calendar", true, [e])).Events.Count == 1));
    }

    [Theory]
    [InlineData("webcal://p01-calendars.icloud.com/x.ics", "https://p01-calendars.icloud.com/x.ics")]
    [InlineData("https://calendar.google.com/calendar/ical/a/private-b/basic.ics", "https://calendar.google.com/calendar/ical/a/private-b/basic.ics")]
    [InlineData("ftp://x", null)]
    [InlineData("not a link", null)]
    public void Normalizes_links(string input, string? expected) =>
        Assert.Equal(expected, IcsCalendar.Normalize(input)?.ToString());

    [Fact]
    public void Reads_a_toast()
    {
        const string xml = """
            <toast><visual><binding template="ToastGeneric">
              <text>NewStreamer is live!</text>
              <text>Playing   Counter-Strike 2</text>
              <text>Come watch</text>
              <text placement="attribution">www.twitch.tv</text>
              <image placement="appLogoOverride" src="file:///C:/Users/x/AppData/Local/Temp/icon.png"/>
            </binding></visual></toast>
            """;
        var c = Toasts.Parse(xml)!;
        Assert.Equal("NewStreamer is live!", c.Title);
        Assert.Equal("Playing Counter-Strike 2 · Come watch", c.Body);
        Assert.Equal("www.twitch.tv", c.Attribution);
        Assert.Equal(@"C:\Users\x\AppData\Local\Temp\icon.png", c.Image);
        Assert.Null(Toasts.Parse("<toast/>"));
        Assert.Null(Toasts.Parse("not xml"));
    }

    [Theory]
    [InlineData("com.squirrel.Discord.Discord", "Discord")]
    [InlineData("Chrome", "Chrome")]
    [InlineData("MSEdge", "Edge")]
    [InlineData("308046B0AF4A39CB", "308046B0AF4A39CB")]
    [InlineData("Microsoft.WindowsStore_8wekyb3d8bbwe!App", "WindowsStore")]
    public void Names_the_app(string appId, string name) => Assert.Equal(name, Toasts.AppName(appId));

    [Theory]
    [InlineData("www.youtube.com", "YouTube")]
    [InlineData("https://m.twitch.tv", "Twitch")]
    [InlineData("kick.com", "Kick")]
    [InlineData("www.example.org", "example.org")]
    [InlineData(null, null)]
    public void Names_the_site(string? attribution, string? name) => Assert.Equal(name, Toasts.SiteName(attribution));

    [Fact]
    public void Notifications_are_sanitized_newest_first()
    {
        var m = MediaHub.SanitizeNotifications(new NotificationsMessage(1, "notifications",
        [
            new PcNotification("a1", "Discord", null, "Old", null, 1000, false),
            new PcNotification("a2", "Chrome", "YouTube", "New\u0007", "Body", 2000, true),
            new PcNotification("BAD", "x", null, "x", null, 3000, false),
            new PcNotification("a3", "x", null, "x", null, 0, false),
        ]));
        Assert.Equal(["a2", "a1"], m.Items.Select(n => n.Id));
        Assert.Equal("New", m.Items[0].Title);
    }
}
