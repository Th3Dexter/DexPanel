using System.Drawing;
using System.Windows.Forms;
using DexPanel.Companion.Ui;

namespace DexPanel.Companion;

/// <summary>"Panel" page: turn the panel on/off, the phone's pairing details, this app.</summary>
internal sealed class PanelPage : Stack
{
    private readonly CompanionState _state;

    private readonly IconTile _powerTile = new(Theme.Glyph.Power, Theme.Faint, 52);
    private readonly StatusLabel _panelStatus = new(Theme.Big);
    private readonly Label _panelHint = Make.Text("", Theme.Body, Theme.Muted, 520);
    private readonly ToggleSwitch _toggle = new() { Anchor = AnchorStyles.None };
    private readonly PillButton _restart = new("Restart", Theme.Glyph.Refresh) { Anchor = AnchorStyles.None, Margin = new Padding(0, 0, 20, 0) };

    private readonly Label _code = Make.Text("········", Theme.Code);
    private readonly PillButton _copyCode = new("Copy code", Theme.Glyph.Copy);
    private readonly Label _app = Value();
    private readonly Label _pairLink = Value();
    private readonly Label _setup = Value();

    private readonly StatusLabel _link = new();
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 2000 };

    public PanelPage(CompanionState state)
    {
        _state = state;

        // ── Panel on/off ──
        var power = new Card { Height = 112 };
        var powerGrid = Make.Grid(true, false, true, true);
        powerGrid.Dock = DockStyle.Fill;
        powerGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _powerTile.Anchor = AnchorStyles.Left;
        var text = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
        text.Controls.Add(_panelStatus);
        _panelHint.Margin = new Padding(2, 2, 0, 0);
        text.Controls.Add(_panelHint);
        powerGrid.Controls.AddRange([_powerTile, text, _restart, _toggle]);
        power.Controls.Add(powerGrid);
        _toggle.Toggled += (_, _) => Run(_toggle.Checked ? PanelControl.TurnOn : PanelControl.TurnOff);
        _restart.Click += (_, _) => Run(PanelControl.Restart);

        // ── Phone ──
        var phone = new Card("Connect a phone") { Height = 330 };
        var phoneRows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
        phoneRows.Controls.Add(Caption("PAIRING CODE"));
        _code.Margin = new Padding(0, 0, 20, 0);
        _code.Anchor = AnchorStyles.Left;
        _copyCode.Anchor = AnchorStyles.Left;
        var codeRow = Make.Row(_code, _copyCode);
        codeRow.Margin = new Padding(0, 2, 0, 14);
        phoneRows.Controls.Add(codeRow);
        _copyCode.Click += (_, _) => Copy(_copyCode, _state.Agent?.PairingCode);

        var links = Make.Grid(true, false, true);
        links.AutoSize = true;
        links.Dock = DockStyle.Top;
        AddLink(links, "App address", _app, () => _state.Agent?.AppUrl);
        AddLink(links, "Pairing link", _pairLink, () => _state.Agent?.PairingUrl);
        AddLink(links, "First-time setup", _setup, () => _state.Agent?.SetupUrl);
        phoneRows.Controls.Add(links);
        var phoneHint = Make.Text("New phone: open First-time setup in Safari and trust the certificate. Then open the app address, or simply the pairing link, and enter the code.",
            Theme.Small, Theme.Muted, 640);
        phoneHint.Margin = new Padding(0, 14, 0, 0);
        phoneRows.Controls.Add(phoneHint);
        phone.Controls.Add(phoneRows);

        // ── This app ──
        var app = new Card("This app") { Height = 140 };
        var appGrid = Make.Grid(false, true);
        appGrid.Dock = DockStyle.Fill;
        var appText = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(0) };
        appText.Controls.Add(_link);
        var note = Make.Text("Music, volumes and Stream Deck buttons reach the phone through this app. Closing the window keeps it running next to the clock; it starts when you sign in.",
            Theme.Small, Theme.Muted, 520);
        note.Margin = new Padding(0, 4, 0, 0);
        appText.Controls.Add(note);
        var logs = new PillButton("Open log folder", Theme.Glyph.Folder) { Anchor = AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(0) };
        logs.Click += (_, _) => Shell.Open(CompanionLog.Folder);
        appGrid.Controls.AddRange([appText, logs]);
        app.Controls.Add(appGrid);

        // ── Ending apps from the phone ──
        var endCard = new Card("Phone controls") { Height = 120 };
        var endGrid = Make.Grid(false, true);
        endGrid.Dock = DockStyle.Fill;
        var endText = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
        endText.Controls.Add(Make.Text("Let the phone end apps", Theme.Body, Theme.Text));
        var endNote = Make.Text("The System page can close an app that hangs. Only your own apps — never Windows or DexPanel itself.",
            Theme.Small, Theme.Muted, 520);
        endNote.Margin = new Padding(0, 2, 0, 0);
        endText.Controls.Add(endNote);
        var endToggle = new ToggleSwitch { Anchor = AnchorStyles.Right, Checked = ProcessControl.AllowEnd };
        endToggle.Toggled += (_, _) => ProcessControl.AllowEnd = endToggle.Checked;
        endGrid.Controls.AddRange([endText, endToggle]);
        endCard.Controls.Add(endGrid);

        Controls.AddRange([power, phone, endCard, app]);

        _state.Changed += ShowAgent;
        _refresh.Tick += (_, _) => RefreshPanel();
        VisibleChanged += (_, _) =>
        {
            _refresh.Enabled = Visible;
            if (Visible) RefreshPanel();
        };
        ShowAgent();
        RefreshPanel();
    }

    private bool _busy;

    private void RefreshPanel()
    {
        if (_busy) return;
        var s = PanelControl.Current();
        var (text, color) = s switch
        {
            PanelControl.State.Running => ("Panel is on", Theme.Green),
            PanelControl.State.Starting => ("Starting…", Theme.Orange),
            PanelControl.State.Stopping => ("Stopping…", Theme.Orange),
            PanelControl.State.Missing => ("Not installed", Theme.Red),
            _ => ("Panel is off", Theme.Faint),
        };
        _panelStatus.Set(text, color);
        _powerTile.Set(Theme.Glyph.Power, s == PanelControl.State.Running ? Theme.Green : s == PanelControl.State.Missing ? Theme.Red : Theme.Muted);
        _toggle.Checked = s is PanelControl.State.Running or PanelControl.State.Starting;
        _toggle.Enabled = s is PanelControl.State.Running or PanelControl.State.Stopped;
        _restart.Enabled = s == PanelControl.State.Running;
        _panelHint.Text = s switch
        {
            PanelControl.State.Missing => "Run scripts\\install.ps1 as administrator.",
            PanelControl.State.Stopped when PanelControl.WantedOff => "Stays off, also after restarting the PC, until you turn it on here.",
            PanelControl.State.Stopped => "The phone can't connect while the panel is off.",
            _ => "Runs in the background; the phone connects over your Wi-Fi.",
        };
    }

    private void Run(Func<string?> action)
    {
        _busy = true;
        _toggle.Enabled = _restart.Enabled = false;
        _panelStatus.Set(_toggle.Checked ? "Starting…" : "Stopping…", Theme.Orange);
        UseWaitCursor = true;
        Task.Run(() =>
        {
            var error = action();
            BeginInvoke(() =>
            {
                _busy = false;
                UseWaitCursor = false;
                if (error is not null) MessageBox.Show(this, error, "DexPanel", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                RefreshPanel();
            });
        });
    }

    private void ShowAgent()
    {
        var a = _state.Agent;
        _code.Text = a?.PairingCode ?? "········";
        _code.ForeColor = a is null ? Theme.Faint : Theme.Text;
        _copyCode.Enabled = a is not null;
        _app.Text = a?.AppUrl ?? "—";
        _pairLink.Text = a?.PairingUrl ?? "—";
        _setup.Text = a?.SetupUrl ?? "—";
        if (_state.AgentConnected) _link.Set("Connected to the panel", Theme.Green);
        else _link.Set("Waiting for the panel…", Theme.Orange, Theme.Muted);
    }

    private static void AddLink(TableLayoutPanel grid, string caption, Label value, Func<string?> get)
    {
        var copy = new PillButton("", Theme.Glyph.Copy) { Margin = new Padding(0, 3, 0, 3) };
        copy.Click += (_, _) => Copy(copy, get());
        var c = Make.Text(caption, Theme.Body, Theme.Muted);
        c.Anchor = AnchorStyles.Left;
        c.Margin = new Padding(0, 0, 20, 0);
        grid.Controls.Add(c);
        grid.Controls.Add(value);
        grid.Controls.Add(copy);
    }

    /// <summary>Copies and briefly shows a check mark on the button.</summary>
    private static void Copy(PillButton button, string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { return; } // clipboard busy
        var glyph = button.Glyph;
        button.Glyph = Theme.Glyph.Check;
        var t = new System.Windows.Forms.Timer { Interval = 1200 };
        t.Tick += (_, _) =>
        {
            t.Dispose();
            button.Glyph = glyph;
        };
        t.Start();
    }

    private static Label Caption(string text)
    {
        var l = Make.Text(text, Theme.Small, Theme.Muted);
        l.Margin = new Padding(0, 0, 0, 2);
        return l;
    }

    private static Label Value() => new()
    {
        AutoSize = false,
        AutoEllipsis = true,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = Theme.Mono,
        ForeColor = Theme.Text,
        UseMnemonic = false,
        Margin = new Padding(0, 0, 12, 0),
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _state.Changed -= ShowAgent;
            _refresh.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class Shell
{
    /// <summary>Opens a file, folder or address the way double-clicking would.</summary>
    public static void Open(string target, string? args = null)
    {
        try
        {
            Directory.CreateDirectory(CompanionLog.Folder);
            var psi = new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true };
            if (args is not null) psi.Arguments = args;
            using var _ = System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            CompanionLog.Write($"Open {target}", ex);
        }
    }
}
