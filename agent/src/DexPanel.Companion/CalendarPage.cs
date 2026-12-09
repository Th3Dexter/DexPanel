using System.Drawing;
using System.Windows.Forms;
using DexPanel.Companion.Ui;

namespace DexPanel.Companion;

/// <summary>"Calendar" page: the iCal links shown on the phone, and where notifications come from.</summary>
internal sealed class CalendarPage : Stack
{
    private readonly Card _listCard = new("Calendars");
    private readonly TableLayoutPanel _rows = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Margin = new Padding(0) };
    private readonly Label _empty = Make.Text("No calendar yet. Add one below.", Theme.Body, Theme.Muted);
    private readonly InputBox _name = new("Name, e.g. Personal");
    private readonly InputBox _url = new("https://calendar.google.com/calendar/ical/…/basic.ics", Theme.Mono);
    private readonly PillButton _add = new("Add", Theme.Glyph.Add, ButtonKind.Primary) { Margin = new Padding(0) };
    private readonly Label _error = Make.Text("", Theme.Small, Theme.Orange);
    private List<CalendarFile.Link> _links = CalendarFile.Load();

    public CalendarPage()
    {
        // ── The calendars ──
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var listBody = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
        listBody.Controls.Add(_rows);
        listBody.Controls.Add(_empty);

        var form = Make.Grid(false, false, true);
        form.Dock = DockStyle.Top;
        form.AutoSize = true;
        form.Margin = new Padding(0, 14, 0, 0);
        form.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, 32);
        form.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 68);
        _name.Anchor = _url.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _name.Margin = _url.Margin = new Padding(0, 0, 8, 0);
        _add.Anchor = AnchorStyles.Left;
        form.Controls.AddRange([_name, _url, _add]);
        listBody.Controls.Add(form);
        _error.Margin = new Padding(0, 6, 0, 0);
        listBody.Controls.Add(_error);
        _listCard.Controls.Add(listBody);
        _add.Click += (_, _) => Add();
        _url.Box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Add(); } };

        // ── Where the link comes from ──
        var help = new Card("Where to find the calendar link") { Height = 196 };
        help.Controls.Add(Steps(
            ("Google Calendar", "calendar.google.com → ⚙ Settings → your calendar → Integrate calendar → Secret address in iCal format."),
            ("Outlook.com", "outlook.live.com → ⚙ Settings → Calendar → Shared calendars → Publish a calendar → ICS link."),
            ("iCloud", "Calendar on iPhone → ⓘ next to the calendar → Public Calendar on → Share Link (webcal:// works)."),
            ("Note", "The link works like a password for reading that calendar. It stays on this PC; the phone only gets the events.")));

        // ── Notifications ──
        var notes = new Card("Notifications") { Height = 140 };
        var notesGrid = Make.Grid(false, true);
        notesGrid.Dock = DockStyle.Fill;
        notesGrid.Controls.Add(Make.Text(
            "Notifications shown by Windows (Discord, browsers for YouTube, Twitch, Kick and other sites, …) also appear on the phone's Calendar page, newest at the top. "
            + "An app that may not show notifications in Windows Settings, or Do not disturb, keeps them off the phone too.",
            Theme.Small, Theme.Muted, 560));
        var settings = new PillButton("Notification settings", Theme.Glyph.More) { Anchor = AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(0) };
        settings.Click += (_, _) => Shell.Open("ms-settings:notifications");
        notesGrid.Controls.Add(settings);
        notes.Controls.Add(notesGrid);

        Controls.AddRange([_listCard, help, notes]);
        ShowList();
    }

    private void Add()
    {
        _error.Text = "";
        var url = _url.Text.Trim();
        if (IcsCalendar.Normalize(url) is null)
        {
            _error.Text = "That doesn't look like a calendar link (https://… or webcal://…).";
            return;
        }
        if (_links.Count >= CalendarFile.MaxCalendars)
        {
            _error.Text = $"Up to {CalendarFile.MaxCalendars} calendars.";
            return;
        }
        if (_links.Any(l => string.Equals(l.Url.Trim(), url, StringComparison.OrdinalIgnoreCase)))
        {
            _error.Text = "This calendar is already there.";
            return;
        }
        var name = string.IsNullOrWhiteSpace(_name.Text) ? $"Calendar {_links.Count + 1}" : _name.Text.Trim();
        var color = CalendarFile.Colors.FirstOrDefault(c => _links.All(l => l.Color != c)) ?? CalendarFile.Colors[0];
        _links.Add(new CalendarFile.Link(name, url, color));
        if (Save())
        {
            _name.Text = _url.Text = "";
            ShowList();
        }
    }

    private void Remove(CalendarFile.Link link)
    {
        _links.Remove(link);
        Save();
        ShowList();
    }

    private bool Save()
    {
        try
        {
            CalendarFile.Save(_links);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _error.Text = $"Could not save: {ex.Message}";
            return false;
        }
    }

    private void ShowList()
    {
        _rows.SuspendLayout();
        foreach (Control c in _rows.Controls.Cast<Control>().ToList()) c.Dispose();
        _rows.Controls.Clear();
        foreach (var link in _links)
        {
            var dot = new StatusLabel { Text = "", Dot = Theme.ParseHex(link.Color) ?? Theme.Accent, Margin = new Padding(0, 8, 4, 8), Anchor = AnchorStyles.Left };
            var name = Make.Text(link.Name, Theme.Strong);
            name.Anchor = AnchorStyles.Left;
            name.Margin = new Padding(0, 0, 16, 0);
            var host = Make.Text(IcsCalendar.Normalize(link.Url)?.Host ?? link.Url, Theme.Mono, Theme.Muted);
            host.Anchor = AnchorStyles.Left;
            host.AutoEllipsis = true;
            var remove = new PillButton("", Theme.Glyph.Delete, ButtonKind.Subtle) { Margin = new Padding(0, 2, 0, 2) };
            remove.Click += (_, _) => Remove(link);
            _rows.Controls.AddRange([dot, name, host, remove]);
        }
        _rows.ResumeLayout();
        _empty.Visible = _links.Count == 0;
        _add.Enabled = _links.Count < CalendarFile.MaxCalendars;
        _listCard.Heading = _links.Count == 0 ? "Calendars" : $"Calendars  ·  {_links.Count}";
        // Card height follows the list.
        _listCard.Height = LogicalToDeviceUnits(50 + 18 + Math.Max(1, _links.Count) * 40 + 64 + (_error.Text.Length > 0 ? 20 : 0));
        PerformLayout();
    }

    private static TableLayoutPanel Steps(params (string Title, string Text)[] steps)
    {
        var t = Make.Grid(true, false);
        t.Dock = DockStyle.Fill;
        foreach (var (title, text) in steps)
        {
            var a = Make.Text(title, Theme.Strong);
            a.Margin = new Padding(0, 3, 16, 5);
            var b = Make.Text(text, Theme.Small, Theme.Muted, 560);
            b.Margin = new Padding(0, 4, 0, 5);
            t.Controls.Add(a);
            t.Controls.Add(b);
        }
        return t;
    }
}
