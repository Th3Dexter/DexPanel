using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using DexPanel.Companion.Ui;
using DexPanel.Contracts;

namespace DexPanel.Companion;

/// <summary>
/// "Overview" page: what's in this PC and how well it is set up. The agent reads the hardware and
/// judges it (the same report the phone will show); this page only displays it.
/// </summary>
internal sealed class OverviewPage : Stack
{
    private readonly CompanionState _state;

    private readonly Card _scoreCard = new();
    private readonly ScoreHeader _header = new() { Dock = DockStyle.Fill };
    private readonly PillButton _refresh = new("Check again", Theme.Glyph.Refresh);
    private readonly PillButton _copy = new("Copy report", Theme.Glyph.Copy);

    private readonly Card _partsCard = new("Components");
    private readonly TileGrid _parts = new() { Dock = DockStyle.Fill };
    private readonly SpecTile _psuTile = new(Glyphs.Power, "POWER SUPPLY") { Reused = true };
    private readonly InputBox _psuInput = new("e.g. 750") { Width = 110, Margin = new Padding(0) };
    private readonly PillButton _psuSave = new("Save", null, ButtonKind.Primary) { Margin = new Padding(0) };

    private readonly Card _checksCard = new("Checks");
    private readonly RowList _checks = new() { Dock = DockStyle.Fill };

    private readonly System.Windows.Forms.Timer _live = new() { Interval = 60_000 };
    private readonly Card _gamesCard = new("Game tests");
    private readonly RowList _games = new(gap: 12) { Dock = DockStyle.Fill };

    public OverviewPage(CompanionState state)
    {
        _state = state;

        _scoreCard.Controls.Add(_header);
        _header.Controls.AddRange([_refresh, _copy]);
        _refresh.Click += (_, _) => Request(refresh: true);
        _copy.Click += (_, _) => CopyReport();

        _psuTile.Controls.AddRange([_psuInput, _psuSave]);
        _psuInput.Box.MaxLength = 4;
        _psuInput.Box.KeyPress += (_, e) => e.Handled = !char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar);
        _psuInput.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            SavePsu();
        };
        _psuSave.Click += (_, _) => SavePsu();
        _partsCard.Controls.Add(_parts);

        _checksCard.Controls.Add(_checks);
        _gamesCard.Controls.Add(_games);
        Controls.AddRange([_scoreCard, _partsCard, _gamesCard, _checksCard]);

        _state.Changed += OnConnection;
        _state.HardwareChanged += Render;

        // Kept current while the page is open: a running game test moves on every minute.
        _live.Tick += (_, _) =>
        {
            if (Visible && _state.AgentConnected) Request();
        };
        _live.Start();
        VisibleChanged += (_, _) =>
        {
            if (Visible && _state.Hardware is null) Request();
        };
        Render();
    }

    private void OnConnection()
    {
        // The agent sends its details right after connecting: the pipe is ready for a request.
        if (_state.AgentConnected && _state.Agent is not null && _state.Hardware is null && Visible) Request();
        else Render();
    }

    private void Request(int? psu = null, string? resetGame = null, bool? testing = null, bool refresh = false)
    {
        _state.RequestHardware?.Invoke(new PipeEnvelope(PipeTypes.HardwareRequest, PsuWatts: psu, ResetGame: resetGame,
            GameTesting: testing, Refresh: refresh ? true : null));
        // The answer redraws the page. Rebuilding now would dispose the very button being clicked
        // (Start/Stop testing, Test again live in the rows) while Windows still delivers its click.
        if (_state.Hardware is null) Render();
    }

    private void SavePsu()
    {
        var text = _psuInput.Text.Trim();
        if (text.Length == 0)
        {
            Request(0); // cleared
            return;
        }
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var w) || w < HwProtocol.MinPsuWatts || w > HwProtocol.MaxPsuWatts)
        {
            MessageBox.Show(this, $"Enter the wattage printed on the power supply ({HwProtocol.MinPsuWatts}–{HwProtocol.MaxPsuWatts} W).", "DexPanel",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Request(w);
    }

    // ── Showing the report ──

    private void Render()
    {
        var r = _state.Hardware;
        _refresh.Enabled = _copy.Enabled = _psuSave.Enabled = _state.AgentConnected;
        _copy.Enabled &= r is not null;

        if (r is null)
        {
            _header.Set(null, _state.AgentConnected ? "Reading your hardware…" : "Waiting for the panel…",
                _state.AgentConnected ? "This takes a few seconds." : "The summary appears once the DexPanel panel is running.", null);
            _parts.SetTiles([]);
            _checks.SetRows([]);
            _games.SetRows([]);
            PerformLayout();
            return;
        }

        var problems = r.Findings.Count(f => f.Severity is HwSeverity.Bad or HwSeverity.Warn);
        var tips = r.Findings.Count(f => f.Severity == HwSeverity.Info);
        var verdict = r.Score switch
        {
            >= 90 => "Excellent setup",
            >= 75 => "Good setup",
            >= 50 => "Needs attention",
            _ => "Needs work",
        };
        var summary = problems == 0 && tips == 0 ? "Everything checked looks right."
            : string.Join(" · ", new[] { Count(problems, "thing to fix", "things to fix"), Count(tips, "tip", "tips") }.Where(s => s.Length > 0));
        _header.Set(r.Score, verdict, summary, SystemLine(r));

        _parts.SetTiles(Tiles(r));
        _checks.SetRows([.. r.Findings.Select(f => new FindingRow(f))]);
        var games = r.Games ?? [];
        _games.SetRows([new TestingBar(r.GameTesting, on => Request(testing: on)), .. games.Select(g => (MeasuredRow)new GameResult(g, ResetGame))]);
        if (!_psuInput.Box.Focused) _psuInput.Text = r.Power.PsuW?.ToString(CultureInfo.InvariantCulture) ?? "";
        PerformLayout();
        Invalidate(true);
    }

    private List<SpecTile> Tiles(HardwareReport r)
    {
        var tiles = new List<SpecTile>();

        if (r.Cpu is { } cpu)
            tiles.Add(new SpecTile(Glyphs.Cpu, "PROCESSOR").With(cpu.Name ?? "Processor",
                Join(Plural(cpu.Cores, "core"), Plural(cpu.Threads, "thread"), cpu.Socket)));

        var gpus = r.Gpus;
        if (gpus.Count > 0)
        {
            var g = gpus[0];
            var lines = new List<string> { Join(g.VramMB is { } v ? $"{v / 1024:0.#} GB" : null, Driver(g), g.PcieWidth is { } w ? $"PCIe x{w}" : null) };
            lines.AddRange(gpus.Skip(1).Select(o => $"Also: {o.Name}"));
            tiles.Add(new SpecTile(Glyphs.Gpu, "GRAPHICS").With(g.Name, [.. lines]));
        }

        if (r.Board is { } b)
            tiles.Add(new SpecTile(Glyphs.Board, "MOTHERBOARD").With(Join(b.Manufacturer, b.Product) is { Length: > 0 } board ? board : "Motherboard",
                Join(b.BiosVersion is null ? null : $"BIOS {b.BiosVersion}", Month(b.BiosDate))));

        if (r.Memory is { } m)
        {
            var groups = m.Modules.GroupBy(x => x.CapacityMB).Select(gr => $"{gr.Count()} × {gr.Key / 1024:0.#} GB");
            var speed = m.Modules.Where(x => x.ConfiguredMTs is > 0).Select(x => x.ConfiguredMTs!.Value).DefaultIfEmpty(0).Min();
            tiles.Add(new SpecTile(Glyphs.Memory, "MEMORY").With(Join($"{m.TotalMB / 1024:0.#} GB", m.Kind),
                Join(string.Join(" + ", groups), speed > 0 ? $"{speed} MT/s" : null,
                    m.Channels switch { "single" => "single channel", "dual" => "dual channel", "multi" => "multi-channel", _ => null },
                    m.Slots is { } s ? $"{m.Modules.Count} of {s} slots" : null)));
        }

        if (r.Disks.Count > 0)
        {
            var first = r.Disks[0];
            tiles.Add(new SpecTile(Glyphs.Disk, "STORAGE").With(r.Disks.Count == 1 ? first.Model : $"{r.Disks.Count} drives",
                [.. r.Disks.Select(DiskLine)]));
        }

        var p = r.Power;
        _psuTile.With(p.PsuW is { } psu ? $"{psu} W" : "Not entered",
            p.EstimatedLoadW is { } load
                ? [$"Highest measured draw ~{load} W · {p.RecommendedW} W recommended", "Enter the wattage on its label:"]
                : ["Windows can't read the power supply.", "Enter the wattage on its label:"]);
        tiles.Add(_psuTile);
        return tiles;
    }

    private static string DiskLine(HwDisk d)
    {
        var kind = d.Kind switch { "nvme" => "NVMe SSD", "ssd" => "SATA SSD", "hdd" => "Hard disk", "usb" => "USB drive", _ => null };
        var free = d.Volumes.Count > 0 ? string.Join(", ", d.Volumes.Select(v => $"{v.Letter} {v.FreeGB:0} GB free")) : null;
        return Join(d.Model, DiskSize(d.SizeGB), kind, d.WearPct is { } w ? $"{w} % worn" : null, free);
    }

    private static string DiskSize(double gb) => gb >= 1000 ? $"{gb / 1000:0.#} TB" : $"{gb:0} GB";

    private static string? Driver(HwGpu g)
    {
        if (g.DriverVersion is not { } v) return null;
        // NVIDIA's Windows version 32.0.15.6614 is the driver they call 566.14.
        if (g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
        {
            var digits = string.Concat(v.Split('.').Skip(2)).Where(char.IsAsciiDigit).ToArray();
            if (digits.Length >= 5) v = $"{new string(digits[^5..^2])}.{new string(digits[^2..])}";
        }
        return Join($"driver {v}", Month(g.DriverDate) is { } m ? $"({m})" : null);
    }

    private static string SystemLine(HardwareReport r)
    {
        var s = r.System;
        return Join(Join(s.Os, s.Version), Join(s.Manufacturer, s.Model),
            s.PowerPlan switch
            {
                "powerSaver" => "Power saver",
                "balanced" => "Balanced power",
                "highPerformance" => "High performance",
                "ultimate" => "Ultimate performance",
                _ => null,
            });
    }

    private static string? Month(string? date) =>
        DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("MMM yyyy", CultureInfo.InvariantCulture) : null;

    private static string? Plural(int? n, string word) => n is { } v ? $"{v} {word}{(v == 1 ? "" : "s")}" : null;

    private static string Count(int n, string one, string many) => n == 0 ? "" : $"{n} {(n == 1 ? one : many)}";

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    // ── Copy as text (to keep, send to someone or paste into an AI chat) ──

    private void CopyReport()
    {
        if (_state.Hardware is not { } r) return;
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"DexPanel hardware summary — setup score {r.Score}/100");
        sb.AppendLine(SystemLine(r));
        sb.AppendLine();
        foreach (var t in _parts.Tiles)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{t.Caption}: {t.Title}");
            foreach (var line in t.Lines.Where(l => !l.EndsWith(':')))
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {line}");
        }
        sb.AppendLine();
        foreach (var f in r.Findings)
            sb.AppendLine(CultureInfo.InvariantCulture, $"[{f.Severity}] {f.Title} — {f.Detail}");
        if (r.Games is { Count: > 0 } played)
        {
            sb.AppendLine();
            sb.AppendLine("Game tests (measured while playing):");
            foreach (var g in played)
            {
                var text =
                    $"  {g.Name} ({(g.State == "done" ? $"tested {g.Minutes:0} min" : $"testing, {g.Minutes:0} of {g.TestMinutes:0} min")}): " +
                    $"score {g.Score?.ToString(CultureInfo.InvariantCulture) ?? "–"}, {Fps(g.AvgFps)} average, {Fps(g.LowFps)} 1 % low" +
                    (g.RefreshHz is { } hz ? $" on a {hz} Hz monitor" : "") +
                    $"; GPU {g.Gpu.Avg:0} % (max {g.Gpu.Max:0} %), CPU {g.Cpu.Avg:0} % (max {g.Cpu.Max:0} %, busiest core {g.CoreMax:0} %), RAM {g.Ram.Avg:0} % (max {g.Ram.Max:0} %)" +
                    $"; limited by the graphics card {g.GpuPct} %, the processor {g.CpuPct} %, neither {g.OtherPct} % of the time";
                sb.AppendLine(text);
            }
        }
        try { Clipboard.SetText(sb.ToString()); }
        catch (System.Runtime.InteropServices.ExternalException) { return; }
        _copy.Glyph = Theme.Glyph.Check;
        var timer = new System.Windows.Forms.Timer { Interval = 1200 };
        timer.Tick += (_, _) =>
        {
            timer.Dispose();
            _copy.Glyph = Theme.Glyph.Copy;
        };
        timer.Start();
    }

    private const int GameTestMinutes = 20;

    private static string Fps(double? fps) => fps is { } f ? $"{f:0} FPS" : "– FPS";

    private void ResetGame(string id) => Request(resetGame: id);

    // ── Layout: each card as tall as its content ──

    protected override void OnLayout(LayoutEventArgs levent)
    {
        var s = DeviceDpi / 96f;
        var inner = Math.Max(100, ClientSize.Width - Padding.Horizontal);
        _scoreCard.Height = (int)(132 * s);
        _partsCard.Height = _parts.Measure(inner - _partsCard.Padding.Horizontal) + _partsCard.Padding.Vertical;
        _checksCard.Visible = _checks.HasRows;
        _checksCard.Height = _checks.Measure(inner - _checksCard.Padding.Horizontal) + _checksCard.Padding.Vertical;
        _gamesCard.Visible = _games.HasRows;
        _gamesCard.Height = _games.Measure(inner - _gamesCard.Padding.Horizontal) + _gamesCard.Padding.Vertical;

        // The power supply field sits at the bottom of its tile.
        var pad = (int)(16 * s);
        _psuInput.SetBounds(pad, _psuTile.Height - pad - (int)(34 * s), (int)(110 * s), (int)(34 * s));
        _psuSave.SetBounds(_psuInput.Right + (int)(8 * s), _psuInput.Top, _psuSave.PreferredSize.Width, (int)(34 * s));
        base.OnLayout(levent);
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        PerformLayout();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _state.Changed -= OnConnection;
            _state.HardwareChanged -= Render;
            _live.Dispose();
            _psuTile.Dispose();
        }
        base.Dispose(disposing);
    }

    private static class Glyphs
    {
        public const string Cpu = "\uEEA1";     // CPU (Segoe Fluent Icons, Windows 11)
        public const string Gpu = "\uE7FC";     // Game
        public const string Board = "\uE950";   // Component
        public const string Memory = "\uEEA0";  // RAM (Segoe Fluent Icons, Windows 11)
        public const string Disk = "\uEDA2";    // HardDrive
        public const string Power = "\uE945";   // LightningBolt
        public const string Info = "\uE946";
        public const string Warning = "\uE7BA";
        public const string Error = "\uEA39";   // ErrorBadge
        public const string Check = "\uE73E";
    }

    // ── Drawn pieces ──

    /// <summary>Score ring, verdict, summary and the system line, with the buttons on the right.</summary>
    private sealed class ScoreHeader : DrawnControl
    {
        private int? _score;
        private string _verdict = "", _summary = "";
        private string? _system;

        public void Set(int? score, string verdict, string summary, string? system)
        {
            (_score, _verdict, _summary, _system) = (score, verdict, summary, system);
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            var x = Width;
            foreach (Control c in Controls)
            {
                var size = c.PreferredSize;
                x -= size.Width;
                c.SetBounds(x, (Height - size.Height) / 2, size.Width, size.Height);
                x -= (int)Px(8);
            }
            base.OnLayout(levent);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Smooth(e.Graphics);
            g.Clear(BackColor);
            var d = Math.Min(Height - Px(4), Px(92));
            var ring = new RectangleF(Px(2), (Height - d) / 2, d, d);
            var color = _score switch { null => Theme.Faint, >= 85 => Theme.Green, >= 60 => Theme.Orange, _ => Theme.Red };
            using (var track = new Pen(Theme.Raised, Px(8))) g.DrawEllipse(track, RectangleF.Inflate(ring, -Px(4), -Px(4)));
            if (_score is { } score && score > 0)
            {
                using var arc = new Pen(color, Px(8)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                g.DrawArc(arc, RectangleF.Inflate(ring, -Px(4), -Px(4)), -90, 360f * score / 100);
            }
            TextRenderer.DrawText(g, _score?.ToString(CultureInfo.InvariantCulture) ?? "–", Theme.Title, Rectangle.Round(ring), Theme.Text, BackColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            var buttons = Controls.Count > 0 ? Controls.Cast<Control>().Min(c => c.Left) : Width;
            var x = (int)(ring.Right + Px(22));
            var w = Math.Max(10, buttons - x - (int)Px(16));
            var y = (int)(Height / 2f - Px(36));
            TextRenderer.DrawText(g, _verdict, Theme.Big, new Rectangle(x, y, w, (int)Px(30)), Theme.Text, BackColor, Flags);
            TextRenderer.DrawText(g, _summary, Theme.Body, new Rectangle(x, y + (int)Px(32), w, (int)Px(22)), color == Theme.Faint ? Theme.Muted : color, BackColor, Flags);
            if (_system is not null)
                TextRenderer.DrawText(g, _system, Theme.Small, new Rectangle(x, y + (int)Px(54), w, (int)Px(20)), Theme.Muted, BackColor, Flags);
        }

        private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
    }

    /// <summary>One component: icon, caption, name and detail lines.</summary>
    private sealed class SpecTile : DrawnControl
    {
        public string Caption { get; }
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string Title { get; private set; } = "";

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public IReadOnlyList<string> Lines { get; private set; } = [];
        private readonly string _glyph;

        /// <summary>Kept across reports (it holds the power supply field), so never disposed when replaced.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Reused { get; init; }

        public SpecTile(string glyph, string caption)
        {
            BackColor = Theme.Raised; // what its input box draws its corners on
            _glyph = glyph;
            Caption = caption;
        }

        public SpecTile With(string title, params string[] lines)
        {
            Title = title;
            Lines = [.. lines.Where(l => l.Length > 0)];
            Invalidate();
            return this;
        }

        private float TextLeft => Px(16 + 40 + 14);

        public int Measure(int width)
        {
            var w = Math.Max(10, width - (int)TextLeft - (int)Px(14));
            var h = Px(16) + Px(18) + TextHeight(Title, Theme.Strong, w);
            foreach (var line in Lines) h += Px(2) + TextHeight(line, Theme.Small, w);
            if (Controls.Count > 0) h += Px(10 + 34); // the power supply field
            return (int)Math.Max(h + Px(16), Px(84));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Smooth(e.Graphics);
            g.Clear(Behind);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRounded(g, Theme.Raised, r, Px(10));

            var icon = new RectangleF(Px(16), Px(16), Px(40), Px(40));
            Theme.FillRounded(g, Theme.Mix(Theme.Hover, Theme.Accent, 0.25f), icon, Px(10));
            TextRenderer.DrawText(g, _glyph, Theme.Icons(14f), Rectangle.Round(icon), Theme.Accent, Theme.Mix(Theme.Hover, Theme.Accent, 0.25f),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            var x = (int)TextLeft;
            var w = Math.Max(10, Width - x - (int)Px(14));
            var y = (int)Px(14);
            TextRenderer.DrawText(g, Caption, Theme.Small, new Rectangle(x, y, w, (int)Px(18)), Theme.Muted, Theme.Raised, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            y += (int)Px(18);
            y += Draw(g, Title, Theme.Strong, Theme.Text, x, y, w);
            foreach (var line in Lines) y += (int)Px(2) + Draw(g, line, Theme.Small, Theme.Muted, x, y, w);
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            e.Control!.BackColor = Theme.Raised;
            base.OnControlAdded(e);
        }
    }

    /// <summary>One check: status icon, title and explanation.</summary>
    private sealed class FindingRow(HwFinding finding) : MeasuredRow
    {
        private (string Glyph, Color Color) Look() => finding.Severity switch
        {
            HwSeverity.Bad => (Glyphs.Error, Theme.Red),
            HwSeverity.Warn => (Glyphs.Warning, Theme.Orange),
            HwSeverity.Info => (Glyphs.Info, Theme.Accent),
            _ => (Glyphs.Check, Theme.Green),
        };

        private float TextLeft => Px(36);

        public override int Measure(int width)
        {
            var w = Math.Max(10, width - (int)TextLeft);
            var h = TextHeight(finding.Title, Theme.Strong, w);
            if (finding.Severity != HwSeverity.Good) h += Px(2) + TextHeight(finding.Detail, Theme.Small, w);
            return (int)(h + Px(14));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Smooth(e.Graphics);
            g.Clear(Behind);
            var (glyph, color) = Look();
            TextRenderer.DrawText(g, glyph, Theme.Icons(12f), new Rectangle(0, (int)Px(6), (int)Px(24), (int)Px(20)), color, Behind,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            var x = (int)TextLeft;
            var w = Math.Max(10, Width - x);
            var y = (int)Px(6);
            y += Draw(g, finding.Title, Theme.Strong, Theme.Text, x, y, w);
            // Things that are fine only need their title; the rest say why and what to do.
            if (finding.Severity != HwSeverity.Good)
                Draw(g, finding.Detail, Theme.Small, Theme.Muted, x, y + (int)Px(2), w);
        }
    }

    /// <summary>Game testing on or off, with what it does.</summary>
    private sealed class TestingBar : MeasuredRow
    {
        private readonly bool _on;
        // Null while the base constructor runs: setting the font there already triggers a layout.
        private readonly PillButton? _button;

        public TestingBar(bool on, Action<bool> toggle)
        {
            _on = on;
            _button = new PillButton(on ? "Stop testing" : "Start testing", on ? Theme.Glyph.Cancel : Theme.Glyph.Play,
                on ? ButtonKind.Secondary : ButtonKind.Primary) { Margin = new Padding(0) };
            _button.Click += (_, _) =>
            {
                _button.Enabled = false;
                toggle(!on);
            };
            Controls.Add(_button);
        }

        private string Text0 => _on
            ? $"Testing is on: the first {GameTestMinutes} minutes you play each game full screen are measured — FPS, loads and temperatures, " +
              "from the game itself (no benchmark). Finished tests are kept; stop any time."
            : $"Testing is off. Start it and play: each game is measured during its first {GameTestMinutes} minutes full screen, " +
              "then its result stays here. Nothing is measured while it's off.";

        private int ButtonWidth => _button?.PreferredSize.Width ?? 0;

        private int TextWidth(int width) => Math.Max(10, width - ButtonWidth - (int)Px(20));

        public override int Measure(int width) =>
            (int)Math.Max(TextHeight(Text0, Theme.Body, TextWidth(width)) + Px(4), (_button?.PreferredSize.Height ?? 0) + Px(4));

        protected override void OnLayout(LayoutEventArgs levent)
        {
            if (_button is not null)
            {
                var size = _button.PreferredSize;
                _button.SetBounds(Width - size.Width, 0, size.Width, size.Height);
            }
            base.OnLayout(levent);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Behind);
            Draw(e.Graphics, Text0, Theme.Body, _on ? Theme.Text : Theme.Muted, 0, 0, TextWidth(Width));
        }
    }

    /// <summary>
    /// One game test, laid out like a benchmark result: score ring, FPS against the monitor, average
    /// and highest loads, and what limited the game. While testing, the ring shows the progress.
    /// </summary>
    private sealed class GameResult : MeasuredRow
    {
        private readonly HwGame _g;
        private readonly PillButton _again = new("Test again", Theme.Glyph.Refresh) { Margin = new Padding(0) };

        public GameResult(HwGame game, Action<string> reset)
        {
            _g = game;
            BackColor = Theme.Raised; // what its button draws its corners on
            _again.Click += (_, _) =>
            {
                _again.Enabled = false;
                reset(game.Id);
            };
            _again.Visible = Done;
            Controls.Add(_again);
        }

        private bool Done => _g.State == "done";

        private float Left0 => Px(20 + 88 + 24);

        private (string Text, Color Color) Verdict() => (_g.Verdict, Done) switch
        {
            ("gpu", _) => ($"The graphics card is the limit ({_g.GpuPct} % of the time), as it should be in games. A faster processor wouldn't add FPS.", Theme.Green),
            ("cpu", _) => ($"The processor holds it back ({_g.CpuPct} % of the time): a faster CPU would raise FPS here, a faster graphics card wouldn't.", Theme.Orange),
            ("headroom", _) => ($"Runs below what the PC can do ({_g.OtherPct} % of the time neither was at its limit): FPS cap or V-Sync; room for higher settings.", Theme.Accent),
            ("mixed", _) => ($"Mixed: graphics card {_g.GpuPct} %, processor {_g.CpuPct} %, neither (FPS cap, menus) {_g.OtherPct} % of the time.", Theme.Text),
            _ => ($"So far: graphics card at its limit {_g.GpuPct} %, processor {_g.CpuPct} %, neither {_g.OtherPct} % of the time. The verdict comes when the test ends.", Theme.Muted),
        };

        public override int Measure(int width)
        {
            var w = Math.Max(10, width - (int)Left0 - (int)Px(20));
            return (int)(Px(16 + 26 + 20 + 12 + 60 + 12) + TextHeight(Verdict().Text, Theme.Small, w) + Px(18));
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            var size = _again.PreferredSize;
            _again.SetBounds(Width - (int)Px(16) - size.Width, (int)Px(14), size.Width, size.Height);
            base.OnLayout(levent);
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            e.Control!.BackColor = Theme.Raised;
            base.OnControlAdded(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Smooth(e.Graphics);
            g.Clear(Behind);
            Theme.FillRounded(g, Theme.Raised, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Px(12));
            const TextFormatFlags line = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

            // ── ring: the score once done; while testing, one segment per minute of the test ──
            var d = Px(88);
            var ring = new RectangleF(Px(20), Px(18), d, d);
            var color = RatingColor(_g.Rating);
            if (Done)
            {
                var inner = RectangleF.Inflate(ring, -Px(5), -Px(5));
                using (var track = new Pen(Theme.Hover, Px(8))) g.DrawEllipse(track, inner);
                if (_g.Score is { } score and > 0)
                {
                    using var arc = new Pen(color, Px(8)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                    g.DrawArc(arc, inner, -90, 360f * score / 100);
                }
            }
            else
            {
                var inner = RectangleF.Inflate(ring, -Px(4), -Px(4));
                var segments = Math.Max(1, (int)_g.TestMinutes);
                var filled = Math.Clamp((int)_g.Minutes, 0, segments);
                var step = 360f / segments;
                using var on = new Pen(Theme.Accent, Px(6));
                using var off = new Pen(Theme.Hover, Px(6));
                for (var k = 0; k < segments; k++)
                    g.DrawArc(k < filled ? on : off, inner, -90 + k * step + 2.5f, step - 5f);
            }

            // Number and caption, centred together in the ring.
            var (big, small) = Done
                ? (_g.Score?.ToString(CultureInfo.InvariantCulture) ?? "–", RatingText(_g.Rating))
                : (((int)_g.Minutes).ToString(CultureInfo.InvariantCulture), $"of {_g.TestMinutes:0} min");
            var bigSize = TextRenderer.MeasureText(big, Theme.Title, Size.Empty, TextFormatFlags.NoPadding);
            var smallSize = TextRenderer.MeasureText(small, Theme.Small, Size.Empty, TextFormatFlags.NoPadding);
            var blockTop = ring.Y + (d - bigSize.Height - smallSize.Height + Px(2)) / 2;
            const TextFormatFlags centred = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, big, Theme.Title, new Rectangle((int)ring.X, (int)blockTop, (int)d, bigSize.Height), Theme.Text, Theme.Raised, centred);
            TextRenderer.DrawText(g, small, Theme.Small, new Rectangle((int)ring.X, (int)(blockTop + bigSize.Height - Px(2)), (int)d, smallSize.Height),
                Done ? color : Theme.Muted, Theme.Raised, centred);

            // ── title and details ──
            var x = (int)Left0;
            var right = Width - (int)Px(20) - (Done ? _again.Width + (int)Px(12) : 0);
            TextRenderer.DrawText(g, _g.Name, Theme.Heading, new Rectangle(x, (int)Px(16), right - x, (int)Px(26)), Theme.Text, Theme.Raised, line);
            var when = DateTimeOffset.FromUnixTimeMilliseconds(_g.LastPlayed).LocalDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
            var sub = Join(
                Done ? $"Tested over {_g.Minutes:0} min of play · {when}" : $"Testing while you play · {_g.Minutes:0} of {_g.TestMinutes:0} min",
                _g.RefreshHz is { } hz ? $"{hz} Hz monitor" : null,
                _g.GpuTempMax is { } gt ? $"GPU up to {gt:0} °C" : null,
                _g.CpuTempMax is { } ct ? $"CPU up to {ct:0} °C" : null);
            TextRenderer.DrawText(g, sub, Theme.Small, new Rectangle(x, (int)Px(42), Width - x - (int)Px(20), (int)Px(18)), Theme.Muted, Theme.Raised, line);

            // ── five figures ──
            var boxes = new (string Value, string Label, Color Color)[]
            {
                (_g.AvgFps is { } a ? $"{a:0}" : "–", _g.AvgFps is null ? "FPS not measurable" : "FPS average", FpsColor(_g.AvgFps)),
                (_g.LowFps is { } l ? $"{l:0}" : "–", "FPS 1 % low", FpsColor(_g.LowFps)),
                (Pct(_g.Gpu.Avg), $"GPU · max {Pct(_g.Gpu.Max)}", Theme.Text),
                (Pct(_g.Cpu.Avg), $"CPU · max {Pct(_g.Cpu.Max)}", Theme.Text),
                (Pct(_g.Ram.Avg), $"RAM · max {Pct(_g.Ram.Max)}", Theme.Text),
            };
            var gap = Px(8);
            var top = Px(16 + 26 + 20 + 12);
            var bw = (Width - x - Px(20) - gap * (boxes.Length - 1)) / boxes.Length;
            for (var i = 0; i < boxes.Length; i++)
            {
                var r = new RectangleF(x + i * (bw + gap), top, bw, Px(60));
                Theme.FillRounded(g, Theme.Hover, r, Px(8));
                var (value, label, c) = boxes[i];
                TextRenderer.DrawText(g, value, Theme.Big, new Rectangle((int)(r.X + Px(12)), (int)(r.Y + Px(8)), (int)(r.Width - Px(16)), (int)Px(26)), c, Theme.Hover, line);
                TextRenderer.DrawText(g, label, Theme.Small, new Rectangle((int)(r.X + Px(12)), (int)(r.Y + Px(36)), (int)(r.Width - Px(16)), (int)Px(18)), Theme.Muted, Theme.Hover, line);
            }

            // ── what limited it ──
            var (text, vc) = Verdict();
            Draw(g, text, Theme.Small, vc, x, (int)(top + Px(60 + 12)), Width - x - (int)Px(20));
        }

        private Color FpsColor(double? fps)
        {
            if (fps is not { } f) return Theme.Muted;
            var target = Math.Clamp(_g.RefreshHz ?? 60, 60, 144);
            return f >= target * 0.9 ? Theme.Green : f >= 50 ? Theme.Text : f >= 30 ? Theme.Orange : Theme.Red;
        }

        private static string Pct(double? v) => v is { } p ? $"{p:0} %" : "–";

        private static Color RatingColor(string? rating) => rating switch
        {
            "excellent" => Theme.Green,
            "good" => Theme.Green,
            "ok" => Theme.Orange,
            "poor" => Theme.Red,
            _ => Theme.Muted,
        };

        private static string RatingText(string? rating) => rating switch
        {
            "excellent" => "Excellent",
            "good" => "Good",
            "ok" => "OK",
            "poor" => "Poor",
            _ => "no FPS",
        };
    }

    /// <summary>Tiles in two columns (one when narrow), each row as tall as its tallest tile.</summary>
    private sealed class TileGrid : Panel
    {
        private List<SpecTile> _tiles = [];

        public IReadOnlyList<SpecTile> Tiles => _tiles;

        public void SetTiles(List<SpecTile> tiles)
        {
            Controls.Clear();
            DisposeLater(this, [.. _tiles.Except(tiles).Where(t => t.Reused is false)]);
            _tiles = tiles;
            Controls.AddRange([.. tiles]);
        }

        public int Measure(int width)
        {
            var s = DeviceDpi / 96f;
            var gap = (int)(12 * s);
            var columns = width >= 640 * s ? 2 : 1;
            var colWidth = (width - gap * (columns - 1)) / columns;
            var y = 0;
            for (var i = 0; i < _tiles.Count; i += columns)
            {
                var row = _tiles.Skip(i).Take(columns).ToList();
                var h = row.Max(t => t.Measure(colWidth));
                for (var c = 0; c < row.Count; c++)
                    row[c].SetBounds(c * (colWidth + gap), y, colWidth, h);
                y += h + gap;
            }
            return Math.Max(0, y - gap);
        }
    }

    /// <summary>A row that knows its height for a width.</summary>
    private abstract class MeasuredRow : DrawnControl
    {
        public abstract int Measure(int width);
    }

    /// <summary>Rows top to bottom.</summary>
    private sealed class RowList(int gap = 0) : Panel
    {
        public bool HasRows => Controls.Count > 0;

        public void SetRows(List<MeasuredRow> rows)
        {
            var old = Controls.Cast<Control>().ToList();
            Controls.Clear();
            DisposeLater(this, old);
            Controls.AddRange([.. rows]);
        }

        public int Measure(int width)
        {
            var y = 0;
            foreach (MeasuredRow row in Controls)
            {
                var h = row.Measure(width);
                row.SetBounds(0, y, width, h);
                y += h + (int)(gap * DeviceDpi / 96f);
            }
            return Controls.Count > 0 ? y - (int)(gap * DeviceDpi / 96f) : 0;
        }
    }

    /// <summary>
    /// Disposes replaced rows once the current message is handled: one of them may hold the button
    /// whose click caused the replacement.
    /// </summary>
    private static void DisposeLater(Control owner, List<Control> old)
    {
        if (old.Count == 0) return;
        if (owner.IsHandleCreated && !owner.IsDisposed)
            owner.BeginInvoke(() =>
            {
                foreach (var c in old) c.Dispose();
            });
        else
            foreach (var c in old) c.Dispose();
    }

    private static float TextHeight(string text, Font font, int width) =>
        TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Height;

    private static int Draw(Graphics g, string text, Font font, Color color, int x, int y, int width)
    {
        var h = (int)TextHeight(text, font, width);
        TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, h), color, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        return h;
    }
}
