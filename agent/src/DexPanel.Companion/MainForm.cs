using System.Drawing;
using System.Windows.Forms;
using DexPanel.Companion.Ui;

namespace DexPanel.Companion;

/// <summary>The DexPanel window: a sidebar with the pages Panel, Overview, Stream Deck and Calendar.</summary>
internal sealed class MainForm : Form
{
    private readonly DeckPage _deck;
    private readonly CompanionState _state;
    private readonly StatusLabel _connection = new(Theme.Small);
    private readonly Label _title = Make.Text("", Theme.Title);
    private readonly Label _subtitle = Make.Text("", Theme.Body, Theme.Muted);
    private readonly List<(NavItem Nav, Control Page, string Title, string Subtitle)> _pages = [];

    /// <summary>True once the app is exiting; until then closing the window only hides it.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Exiting { get; set; }

    public MainForm(CompanionState state, Icon icon)
    {
        _state = state;
        Text = "DexPanel";
        Icon = icon;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1240, 780);
        MinimumSize = new Size(880, 600);

        // ── Content ──
        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(36, 26, 36, 28), BackColor = Theme.Background };
        var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        var header = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = Theme.Background };
        _title.Location = new Point(0, 0);
        _subtitle.Location = new Point(2, 44);
        header.Controls.AddRange([_title, _subtitle]);
        content.Controls.Add(host);
        content.Controls.Add(header);

        // ── Sidebar ──
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 236, BackColor = Theme.Sidebar, Padding = new Padding(14, 20, 14, 18) };
        var nav = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Sidebar };
        var brand = new Panel { Width = 208, Height = 64, Margin = new Padding(0, 0, 0, 14), BackColor = Theme.Sidebar };
        var logo = new PictureBox { Image = new Icon(icon, 32, 32).ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(34, 34), Location = new Point(6, 8) };
        var name = Make.Text("DexPanel", Theme.Heading);
        name.Location = new Point(50, 7);
        var tagline = Make.Text("PC panel for your iPhone", Theme.Small, Theme.Muted);
        tagline.Location = new Point(50, 29);
        brand.Controls.AddRange([logo, name, tagline]);
        nav.Controls.Add(brand);

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Theme.Sidebar };
        _connection.Location = new Point(8, 4);
        var version = Make.Text($"Version {typeof(MainForm).Assembly.GetName().Version?.ToString(3)}", Theme.Small, Theme.Faint);
        version.Location = new Point(10, 30);
        footer.Controls.AddRange([_connection, version]);

        sidebar.Controls.Add(nav);
        sidebar.Controls.Add(footer);

        Controls.Add(content);
        Controls.Add(sidebar);

        // ── Pages ──
        var panelPage = new PanelPage(state) { Dock = DockStyle.Fill };
        _deck = new DeckPage { Dock = DockStyle.Fill };
        AddPage(nav, host, "Panel", Theme.Glyph.Home, panelPage, "Panel", "Turn the display on or off and connect a phone.");
        AddPage(nav, host, "Overview", Theme.Glyph.Chart, new OverviewPage(state) { Dock = DockStyle.Fill }, "Overview",
            "What's in this PC and how well it is set up.");
        AddPage(nav, host, "Stream Deck", Theme.Glyph.Tiles, _deck, "Stream Deck", "The buttons on the phone's Deck page. Changes are saved automatically.");
        AddPage(nav, host, "Calendar", Theme.Glyph.Calendar, new CalendarPage { Dock = DockStyle.Fill }, "Calendar",
            "Calendars and notifications on the phone's Calendar page.");
        ShowPage(0);

        _state.Changed += ShowConnection;
        ShowConnection();
    }

    private void AddPage(FlowLayoutPanel nav, Panel host, string text, string glyph, Control page, string title, string subtitle)
    {
        var item = new NavItem(text, glyph) { Width = 208, Margin = new Padding(0, 0, 0, 4) };
        var index = _pages.Count;
        item.Click += (_, _) => ShowPage(index);
        nav.Controls.Add(item);
        page.Visible = false;
        host.Controls.Add(page);
        _pages.Add((item, page, title, subtitle));
    }

    private void ShowPage(int index)
    {
        for (var i = 0; i < _pages.Count; i++)
        {
            _pages[i].Nav.Selected = i == index;
            _pages[i].Page.Visible = i == index;
        }
        _title.Text = _pages[index].Title;
        _subtitle.Text = _pages[index].Subtitle;
    }

    private void ShowConnection()
    {
        if (_state.AgentConnected) _connection.Set("Connected to the panel", Theme.Green, Theme.Muted);
        else _connection.Set("Waiting for the panel", Theme.Orange, Theme.Muted);
    }

    /// <summary>Opens wide enough for two columns of cards, but never larger than the screen it opens on.</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var size = new Size(Math.Min(Width, area.Width * 9 / 10), Math.Min(Height, area.Height * 9 / 10));
        size = new Size(Math.Max(size.Width, MinimumSize.Width), Math.Max(size.Height, MinimumSize.Height));
        if (size != Size)
        {
            Size = size;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.StyleTitleBar(this);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _deck.Flush();
        if (!Exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true; // keep running next to the clock; the phone still needs it
            Hide();
        }
        base.OnFormClosing(e);
    }

    public void ShowOnTop()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _state.Changed -= ShowConnection;
        base.Dispose(disposing);
    }
}
