using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using DexPanel.Companion.Ui;

namespace DexPanel.Companion;

/// <summary>
/// "Stream Deck" page: the phone's Deck buttons, edited in place and saved to deck.json
/// automatically (the companion picks the file up and the phone updates within a second).
/// </summary>
internal sealed class DeckPage : Panel
{
    private static readonly string[] ActionTypes = ["open", "keys", "media", "micMute", "display"];

    private static readonly (string Key, string Caption)[] DisplayCaptions =
    [
        ("external", "Second screen only"), ("extend", "Extend"), ("clone", "Duplicate"), ("internal", "PC screen only"),
    ];

    private static readonly (string Key, string Caption)[] MediaCaptions =
    [
        ("playPause", "Play / pause"), ("next", "Next track"), ("previous", "Previous track"),
        ("volumeUp", "Volume up"), ("volumeDown", "Volume down"), ("mute", "Mute"),
    ];

    private List<DeckFile.Button> _buttons = [];
    private bool _loading;
    private DateTime _lastWrite;
    private bool _winDown;

    // ── left: list ──
    private readonly Card _listCard = new("Buttons");
    private readonly ListBox _list = new()
    {
        Dock = DockStyle.Fill,
        IntegralHeight = false,
        DrawMode = DrawMode.OwnerDrawFixed,
        BorderStyle = BorderStyle.None,
        BackColor = Theme.Surface,
        ForeColor = Theme.Text,
    };
    private readonly PillButton _add = new("Add", Theme.Glyph.Add, ButtonKind.Primary);
    private readonly PillButton _up = new("", Theme.Glyph.Up);
    private readonly PillButton _down = new("", Theme.Glyph.Down);
    private readonly PillButton _remove = new("", Theme.Glyph.Delete, ButtonKind.Danger) { Margin = new Padding(0) };

    // ── right: editor ──
    private readonly Card _editorCard = new();
    private readonly Panel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly TableLayoutPanel _form = new() { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0) };
    private readonly TilePreview _preview = new();
    private readonly InputBox _label = new("Button name");
    private readonly ComboBox _icon = Make.Combo(editable: true);
    private readonly PillButton _iconBrowse = new("Picture…", Theme.Glyph.Picture) { Margin = new Padding(0) };
    private readonly Swatches _color = new();
    private readonly Segmented _type = new(("Open", Theme.Glyph.OpenFile), ("Keys", Theme.Glyph.Keyboard), ("Media", Theme.Glyph.Play), ("Mic", Theme.Glyph.Mic), ("Display", Theme.Glyph.Monitor));
    private readonly Control _targetField;
    private readonly InputBox _target = new("C:\\Program\\app.exe, a folder, https://… or spotify:");
    private readonly PillButton _targetBrowse = new("Browse…", Theme.Glyph.Folder) { Margin = new Padding(0) };
    private readonly Control _argsField;
    private readonly InputBox _args = new("Optional");
    private readonly Control _keysField;
    private readonly InputBox _keys = new("For example Ctrl+Shift+M", Theme.Mono);
    private readonly PillButton _record = new("Record", Theme.Glyph.Record) { Margin = new Padding(0) };
    private readonly Control _mediaField;
    private readonly ComboBox _media = Make.Combo();
    private readonly Control _displayField;
    private readonly ComboBox _display = Make.Combo();
    private readonly Label _hint = Make.Text("", Theme.Small, Theme.Muted, 600);
    private readonly StatusLabel _status = new(Theme.Small);
    private readonly Label _empty = Make.Text("No buttons yet. Click Add.", Theme.Body, Theme.Muted);

    private readonly System.Windows.Forms.Timer _save = new() { Interval = 500 };
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 1500 };

    public DeckPage()
    {
        BackColor = Theme.Background;

        // ── List card ──
        _listCard.Width = 300;
        _listCard.Dock = DockStyle.Left;
        _listCard.Padding = new Padding(10, 50, 10, 12);
        var tools = Make.Row(_add, _up, _down, _remove);
        tools.Dock = DockStyle.Bottom;
        tools.Padding = new Padding(6, 10, 0, 0);
        _listCard.Controls.Add(_list);
        _listCard.Controls.Add(tools);

        // ── Editor card ──
        _editorCard.Dock = DockStyle.Fill;
        _editorCard.Padding = new Padding(24, 22, 24, 18);
        var scroll = _scroll;
        _form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // preview + name + icon
        var top = Make.Grid(true, false);
        top.AutoSize = true;
        top.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        top.Margin = new Padding(0);
        _preview.Margin = new Padding(0, 0, 24, 0);
        var nameAndIcon = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(0) };
        nameAndIcon.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        nameAndIcon.Controls.Add(Caption("Name", first: true));
        _label.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _label.Margin = new Padding(0);
        nameAndIcon.Controls.Add(_label);
        nameAndIcon.Controls.Add(Caption("Icon"));
        var iconRow = Make.Grid(false, true);
        iconRow.AutoSize = true;
        iconRow.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _icon.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        iconRow.Controls.AddRange([_icon, _iconBrowse]);
        nameAndIcon.Controls.Add(iconRow);
        top.Controls.AddRange([_preview, nameAndIcon]);
        _form.Controls.Add(top);

        _form.Controls.Add(Caption("Colour"));
        _color.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _color.Margin = new Padding(0);
        _form.Controls.Add(_color);

        _form.Controls.Add(Caption("When pressed"));
        _type.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _type.Margin = new Padding(0);
        _form.Controls.Add(_type);

        _targetField = Field("Program, file, folder or link", _target, _targetBrowse);
        _argsField = Field("Arguments", _args, null);
        _keysField = Field("Key combination", _keys, _record);
        _mediaField = Field("Media key", _media, null);
        _displayField = Field("Switch to", _display, null);
        _form.Controls.AddRange([_targetField, _argsField, _keysField, _mediaField, _displayField]);

        _hint.Margin = new Padding(0, 12, 0, 0);
        _form.Controls.Add(_hint);
        _status.Margin = new Padding(0, 18, 0, 0);
        _form.Controls.Add(_status);

        scroll.Controls.Add(_form);
        _editorCard.Controls.Add(scroll);
        _empty.Dock = DockStyle.Fill;
        _empty.AutoSize = false;
        _empty.TextAlign = ContentAlignment.MiddleCenter;
        _editorCard.Controls.Add(_empty);

        Controls.Add(_editorCard);
        Controls.Add(new Panel { Dock = DockStyle.Left, Width = 16, BackColor = Theme.Background });
        Controls.Add(_listCard);

        // ── data ──
        _icon.DrawMode = DrawMode.OwnerDrawFixed;
        _icon.Items.Add("");
        _icon.Items.AddRange([.. DeckFile.BuiltInIcons]);
        _icon.DrawItem += DrawIconItem;
        _media.Items.AddRange([.. MediaCaptions.Select(m => m.Caption)]);
        _display.Items.AddRange([.. DisplayCaptions.Select(m => m.Caption)]);

        _list.HandleCreated += (_, _) => _list.ItemHeight = _list.LogicalToDeviceUnits(58);
        _icon.HandleCreated += (_, _) => _icon.ItemHeight = _icon.LogicalToDeviceUnits(26);
        _list.DrawItem += DrawButtonItem;
        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        _add.Click += (_, _) => AddButton();
        _remove.Click += (_, _) => RemoveButton();
        _up.Click += (_, _) => MoveSelected(-1);
        _down.Click += (_, _) => MoveSelected(+1);

        _label.TextChanged += (_, _) => Edit(b => b with { Label = _label.Text });
        _icon.TextChanged += (_, _) => Edit(b => b with { Icon = Blank(_icon.Text) });
        _iconBrowse.Click += (_, _) => BrowseIcon();
        _color.Picked += hex => Edit(b => b with { Color = hex });
        _type.SelectedIndexChanged += (_, _) =>
        {
            if (_type.SelectedIndex >= 0) Edit(b => b with { Action = NewAction(ActionTypes[_type.SelectedIndex], b.Action) }, refresh: true);
        };
        _target.TextChanged += (_, _) => Edit(b => b with { Action = b.Action with { Target = Blank(_target.Text) } });
        _targetBrowse.Click += (_, _) => BrowseTarget();
        _args.TextChanged += (_, _) => Edit(b => b with { Action = b.Action with { Args = Blank(_args.Text) } });
        _keys.TextChanged += (_, _) => Edit(b => b with { Action = b.Action with { Keys = Blank(_keys.Text) } });
        _keys.Box.KeyDown += RecordKeys;
        _keys.Box.KeyUp += (_, e) => { if (e.KeyCode is Keys.LWin or Keys.RWin) _winDown = false; };
        _keys.Box.Leave += (_, _) => SetRecording(false);
        _record.Click += (_, _) => SetRecording(!_keys.Recording);
        _media.SelectedIndexChanged += (_, _) =>
        {
            if (_media.SelectedIndex >= 0) Edit(b => b with { Action = b.Action with { Key = MediaCaptions[_media.SelectedIndex].Key } });
        };
        _display.SelectedIndexChanged += (_, _) =>
        {
            if (_display.SelectedIndex >= 0) Edit(b => b with { Action = b.Action with { Key = DisplayCaptions[_display.SelectedIndex].Key } });
        };

        _save.Tick += (_, _) => Save();
        _watch.Tick += (_, _) => ReloadIfChangedOutside();
        VisibleChanged += (_, _) =>
        {
            _watch.Enabled = Visible;
            if (Visible) ReloadIfChangedOutside();
        };

        LoadFile();
    }

    // ── File ──

    private void LoadFile()
    {
        string text;
        try
        {
            if (!File.Exists(DeckSource.FilePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DeckSource.FilePath)!);
                File.WriteAllText(DeckSource.FilePath, DeckFile.Default);
            }
            text = File.ReadAllText(DeckSource.FilePath);
            _lastWrite = File.GetLastWriteTimeUtc(DeckSource.FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CompanionLog.Write("Deck editor load", ex);
            text = DeckFile.Default;
        }

        var loaded = DeckFile.Load(text);
        _buttons = loaded ?? [];
        var keep = _list.SelectedIndex;
        _loading = true;
        _list.Items.Clear();
        foreach (var _ in _buttons) _list.Items.Add("");
        _loading = false;
        _list.SelectedIndex = _buttons.Count == 0 ? -1 : Math.Clamp(keep, 0, _buttons.Count - 1);
        ShowSelected();
        if (loaded is null)
        {
            _empty.Text = "deck.json has a mistake and can't be read.\nFix it in a text editor, or click Add to start a new list (this replaces the file).";
            _empty.ForeColor = Theme.Orange;
        }
    }

    private void ReloadIfChangedOutside()
    {
        if (_save.Enabled) return; // our own change is waiting to be saved
        try
        {
            if (File.Exists(DeckSource.FilePath) && File.GetLastWriteTimeUtc(DeckSource.FilePath) != _lastWrite) LoadFile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CompanionLog.Write("Deck editor watch", ex); }
    }

    private void Changed()
    {
        _save.Stop();
        _save.Start();
        UpdateTools();
    }

    private void Save()
    {
        _save.Stop();
        try
        {
            var tmp = DeckSource.FilePath + ".tmp";
            File.WriteAllText(tmp, DeckFile.Write(_buttons));
            File.Move(tmp, DeckSource.FilePath, overwrite: true);
            _lastWrite = File.GetLastWriteTimeUtc(DeckSource.FilePath);
            ShowProblem();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CompanionLog.Write("Deck editor save", ex);
            _status.Set($"Could not save: {ex.Message}", Theme.Red, Theme.Red);
        }
    }

    /// <summary>Saves a pending change right away (window closing).</summary>
    public void Flush()
    {
        if (_save.Enabled) Save();
    }

    // ── List ──

    private void AddButton()
    {
        if (_buttons.Count >= DeckFile.MaxButtons) return;
        _empty.Text = "No buttons yet. Click Add.";
        _empty.ForeColor = Theme.Muted;
        var id = DeckFile.NewId("button", _buttons.Select(b => b.Id));
        _buttons.Add(new DeckFile.Button(id, "New button", null, null, new DeckFile.Action("open")));
        _list.Items.Add("");
        _list.SelectedIndex = _buttons.Count - 1;
        Changed();
        _label.Box.Focus();
        _label.Box.SelectAll();
    }

    private void RemoveButton()
    {
        var i = _list.SelectedIndex;
        if (i < 0) return;
        if (MessageBox.Show(this, $"Remove the button \"{_buttons[i].Label}\"?", "DexPanel", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _buttons.RemoveAt(i);
        _list.Items.RemoveAt(i);
        _list.SelectedIndex = Math.Min(i, _buttons.Count - 1);
        ShowSelected();
        Changed();
    }

    private void MoveSelected(int by)
    {
        var i = _list.SelectedIndex;
        var j = i + by;
        if (i < 0 || j < 0 || j >= _buttons.Count) return;
        (_buttons[i], _buttons[j]) = (_buttons[j], _buttons[i]);
        _list.SelectedIndex = j;
        _list.Invalidate();
        Changed();
    }

    private void UpdateTools()
    {
        var i = _list.SelectedIndex;
        _add.Enabled = _buttons.Count < DeckFile.MaxButtons;
        _remove.Enabled = i >= 0;
        _up.Enabled = i > 0;
        _down.Enabled = i >= 0 && i < _buttons.Count - 1;
        _listCard.Heading = $"Buttons  ·  {_buttons.Count} of {DeckFile.MaxButtons}";
    }

    private string? ProblemAt(int index) => DeckFile.Problem(_buttons[index], _buttons.Take(index));

    private void DrawButtonItem(object? sender, DrawItemEventArgs e)
    {
        var g = e.Graphics;
        using (var bg = new SolidBrush(Theme.Surface)) g.FillRectangle(bg, e.Bounds);
        if (e.Index < 0 || e.Index >= _buttons.Count) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var s = _list.DeviceDpi / 96f;
        var b = _buttons[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;
        var row = new RectangleF(e.Bounds.X + 2 * s, e.Bounds.Y + 2 * s, e.Bounds.Width - 4 * s, e.Bounds.Height - 4 * s);
        var fill = selected ? Theme.Raised : Theme.Surface;
        if (selected) Theme.FillRounded(g, fill, row, 9 * s);

        var tile = new RectangleF(row.X + 8 * s, row.Y + (row.Height - 38 * s) / 2, 38 * s, 38 * s);
        TilePreview.DrawIcon(g, b, tile, s, compact: true);

        var x = (int)(tile.Right + 12 * s);
        var w = (int)(row.Right - x - 30 * s);
        var name = string.IsNullOrWhiteSpace(b.Label) ? "(no name)" : b.Label;
        TextRenderer.DrawText(g, name, Theme.Strong, new Rectangle(x, (int)(row.Y + 9 * s), w, (int)(20 * s)), Theme.Text, fill, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, Summary(b), Theme.Small, new Rectangle(x, (int)(row.Y + 29 * s), w, (int)(18 * s)), Theme.Muted, fill, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (ProblemAt(e.Index) is not null)
            TextRenderer.DrawText(g, Theme.Glyph.Warning, Theme.Icons(10f), new Rectangle((int)(row.Right - 28 * s), (int)row.Y, (int)(20 * s), (int)row.Height), Theme.Orange, fill,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
    }

    private static string Summary(DeckFile.Button b) => b.Action.Type switch
    {
        "open" => b.Action.Target is { } t ? Path.GetFileName(t.TrimEnd('\\', '/')) is { Length: > 0 } f ? f : t : "Opens…",
        "keys" => b.Action.Keys ?? "Keys…",
        "media" => MediaCaptions.FirstOrDefault(m => m.Key == b.Action.Key).Caption ?? "Media key",
        "micMute" => "Mute / unmute microphone",
        "display" => DisplayCaptions.FirstOrDefault(m => m.Key == b.Action.Key).Caption ?? "Displays",
        _ => b.Action.Type,
    };

    // ── Editor ──

    private DeckFile.Button? Selected => _list.SelectedIndex is var i && i >= 0 && i < _buttons.Count ? _buttons[i] : null;

    private void ShowSelected()
    {
        if (_loading) return;
        UpdateTools();
        var b = Selected;
        _scroll.Visible = b is not null;
        _empty.Visible = b is null;
        if (b is null) return;

        _loading = true;
        SetRecording(false);
        _label.Text = b.Label;
        _icon.Text = b.Icon ?? "";
        _color.Value = b.Color;
        _type.SelectedIndex = Math.Max(0, Array.IndexOf(ActionTypes, b.Action.Type));
        _target.Text = b.Action.Target ?? "";
        _args.Text = b.Action.Args ?? "";
        _keys.Text = b.Action.Keys ?? "";
        _media.SelectedIndex = Math.Max(0, Array.FindIndex(MediaCaptions, m => m.Key == b.Action.Key));
        _display.SelectedIndex = Math.Max(0, Array.FindIndex(DisplayCaptions, m => m.Key == b.Action.Key));
        _loading = false;

        var type = b.Action.Type;
        _form.SuspendLayout();
        _targetField.Visible = _argsField.Visible = type == "open";
        _keysField.Visible = type == "keys";
        _mediaField.Visible = type == "media";
        _displayField.Visible = type == "display";
        _form.ResumeLayout();
        _preview.Button = b;
        UpdateHint();
        ShowProblem();
    }

    private void UpdateHint()
    {
        _hint.Text = Selected?.Action.Type switch
        {
            "open" => "A program (.exe), file, folder, web address, or an app link like spotify: or steam://open/main. %VARIABLES% such as %LOCALAPPDATA% work. Without an icon, a program's own icon is used.",
            "keys" => _keys.Recording
                ? "Press the combination now… (Esc cancels)"
                : "Click Record and press the keys, or type them: Ctrl, Shift, Alt, Win, A–Z, 0–9, F1–F24, Space, Enter, Esc, Tab, arrows, PrintScreen.",
            "micMute" => "Toggles the default microphone. The button glows red on the phone while the microphone is muted.",
            "media" => "Works with Spotify, browsers and other players.",
            "display" => "Same as Win+P. \"Second screen only\" turns off the main screen and keeps the other one; \"Extend\" turns both on again.",
            _ => "",
        };
    }

    /// <summary>Applies an edit to the selected button and schedules the save.</summary>
    private void Edit(Func<DeckFile.Button, DeckFile.Button> change, bool refresh = false)
    {
        if (_loading || Selected is not { } b) return;
        var i = _list.SelectedIndex;
        _buttons[i] = change(b);
        _list.Invalidate();
        _preview.Button = _buttons[i];
        if (refresh) ShowSelected();
        else ShowProblem();
        Changed();
        _status.Set("Saving…", Theme.Faint, Theme.Muted);
    }

    private void ShowProblem()
    {
        if (Selected is null) return;
        var problem = ProblemAt(_list.SelectedIndex);
        if (problem is not null) _status.Set($"Not on the phone until fixed: {problem}", Theme.Orange, Theme.Orange);
        else if (!_save.Enabled) _status.Set("Saved · the phone updates automatically", Theme.Green, Theme.Muted);
    }

    private static DeckFile.Action NewAction(string type, DeckFile.Action old) => old.Type == type ? old : type switch
    {
        "open" => new DeckFile.Action("open", Target: old.Target),
        "keys" => new DeckFile.Action("keys", Keys: old.Keys),
        "media" => new DeckFile.Action("media", Key: DeckFile.MediaKeys.Contains(old.Key) ? old.Key : "playPause"),
        "display" => new DeckFile.Action("display", Key: "external"),
        _ => new DeckFile.Action(type),
    };

    private void BrowseIcon()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Choose a picture for the button",
            Filter = "Pictures and programs (*.png;*.ico;*.exe)|*.png;*.ico;*.exe|All files (*.*)|*.*",
        };
        if (DeckFile.IsFileIcon(_icon.Text) && Path.GetDirectoryName(Environment.ExpandEnvironmentVariables(_icon.Text)) is { Length: > 0 } dir && Directory.Exists(dir))
            dlg.InitialDirectory = dir;
        if (dlg.ShowDialog(this) == DialogResult.OK) _icon.Text = dlg.FileName;
    }

    private void BrowseTarget()
    {
        using var dlg = new OpenFileDialog { Title = "Choose what the button opens", Filter = "Programs (*.exe)|*.exe|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _target.Text = dlg.FileName;
        if (_label.Text is "New button" or "") _label.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
    }

    // ── Key recording ──

    private void SetRecording(bool on)
    {
        _keys.Recording = on;
        _keys.Box.ReadOnly = on;
        _keys.Invalidate();
        _winDown = false;
        _record.Text = on ? "Stop" : "Record";
        _record.Kind = on ? ButtonKind.Danger : ButtonKind.Secondary;
        if (on) _keys.Box.Focus();
        UpdateHint();
    }

    /// <summary>Recording: turns the pressed combination into text like "Ctrl+Shift+M".</summary>
    private void RecordKeys(object? sender, KeyEventArgs e)
    {
        if (!_keys.Recording) return;
        e.SuppressKeyPress = true;
        e.Handled = true;
        if (e.KeyCode is Keys.LWin or Keys.RWin)
        {
            _winDown = true;
            return;
        }
        if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu) return; // wait for the main key
        if (e.KeyCode == Keys.Escape && !e.Control && !e.Shift && !e.Alt && !_winDown)
        {
            SetRecording(false);
            return;
        }
        if (KeyName(e.KeyCode) is not { } name) return;

        var parts = new List<string>();
        if (e.Control) parts.Add("Ctrl");
        if (e.Shift) parts.Add("Shift");
        if (e.Alt) parts.Add("Alt");
        if (_winDown) parts.Add("Win");
        parts.Add(name);
        SetRecording(false);
        _keys.Text = string.Join('+', parts);
    }

    private static string? KeyName(Keys k) => k switch
    {
        >= Keys.A and <= Keys.Z => k.ToString(),
        >= Keys.D0 and <= Keys.D9 => ((char)('0' + (k - Keys.D0))).ToString(),
        >= Keys.NumPad0 and <= Keys.NumPad9 => ((char)('0' + (k - Keys.NumPad0))).ToString(),
        >= Keys.F1 and <= Keys.F24 => k.ToString(),
        Keys.Space => "Space",
        Keys.Enter => "Enter",
        Keys.Escape => "Esc",
        Keys.Tab => "Tab",
        Keys.Back => "Backspace",
        Keys.Delete => "Delete",
        Keys.Insert => "Insert",
        Keys.Home => "Home",
        Keys.End => "End",
        Keys.PageUp => "PageUp",
        Keys.PageDown => "PageDown",
        Keys.Up => "Up",
        Keys.Down => "Down",
        Keys.Left => "Left",
        Keys.Right => "Right",
        Keys.PrintScreen => "PrintScreen",
        Keys.VolumeUp => "VolumeUp",
        Keys.VolumeDown => "VolumeDown",
        Keys.VolumeMute => "VolumeMute",
        Keys.MediaNextTrack => "MediaNext",
        Keys.MediaPreviousTrack => "MediaPrevious",
        Keys.MediaStop => "MediaStop",
        Keys.MediaPlayPause => "MediaPlayPause",
        _ => null,
    };

    // ── Helpers ──

    private void DrawIconItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var selected = (e.State & DrawItemState.Selected) != 0;
        var back = selected ? Theme.Hover : Theme.Raised;
        using (var bg = new SolidBrush(back)) e.Graphics.FillRectangle(bg, e.Bounds);
        var name = (string)_icon.Items[e.Index]!;
        var s = _icon.DeviceDpi / 96f;
        var glyphRect = new Rectangle(e.Bounds.X + (int)(6 * s), e.Bounds.Y, (int)(22 * s), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, name.Length == 0 ? Theme.Glyph.More : Theme.Glyph.ForIcon(name), Theme.Icons(10f), glyphRect, Theme.Text, back,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(e.Graphics, name.Length == 0 ? "Automatic" : name, Theme.Body,
            new Rectangle(glyphRect.Right + (int)(8 * s), e.Bounds.Y, e.Bounds.Width, e.Bounds.Height), Theme.Text, back, TextFormatFlags.VerticalCenter);
    }

    private static TableLayoutPanel Field(string caption, Control input, Control? extra)
    {
        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.Controls.Add(Caption(caption));
        var row = Make.Grid(false, true);
        row.AutoSize = true;
        row.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        input.Margin = new Padding(0, 0, extra is null ? 0 : 8, 0);
        row.Controls.Add(input);
        if (extra is not null) row.Controls.Add(extra);
        else row.SetColumnSpan(input, 2);
        t.Controls.Add(row);
        return t;
    }

    private static Label Caption(string text, bool first = false)
    {
        var l = Make.Text(text, Theme.Strong, Theme.Muted);
        l.Margin = new Padding(0, first ? 0 : 16, 0, 6);
        return l;
    }

    private static string? Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Flush();
            _save.Dispose();
            _watch.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>How the button looks on the phone: a dark tile with a glow in its colour, icon and name.</summary>
internal sealed class TilePreview : Control
{
    private DeckFile.Button? _button;
    private static readonly Dictionary<string, Bitmap?> Pictures = new(StringComparer.OrdinalIgnoreCase);

    public TilePreview()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Size = new Size(128, 128);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public DeckFile.Button? Button { get => _button; set { _button = value; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_button is not { } b) return;
        var s = DeviceDpi / 96f;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        var color = Theme.ParseHex(b.Color);
        using (var path = Theme.Rounded(r, 22 * s))
        {
            using (var fill = new SolidBrush(Color.FromArgb(12, 12, 13))) g.FillPath(fill, path);
            if (color is { } c)
            {
                using var glowPath = new GraphicsPath();
                glowPath.AddEllipse(r.X - r.Width * 0.3f, r.Y - r.Height * 0.45f, r.Width * 1.6f, r.Height * 1.3f);
                using var glow = new PathGradientBrush(glowPath) { CenterColor = Color.FromArgb(90, c), SurroundColors = [Color.FromArgb(0, c)] };
                var clip = g.Clip;
                g.SetClip(path);
                g.FillPath(glow, glowPath);
                g.Clip = clip;
            }
            using var border = new Pen(color is { } bc ? Color.FromArgb(110, bc) : Color.FromArgb(40, 40, 44), 1f);
            g.DrawPath(border, path);
        }
        var icon = new RectangleF(r.X + (r.Width - 44 * s) / 2, r.Y + 24 * s, 44 * s, 44 * s);
        DrawIcon(g, b, icon, s, compact: false);
        var label = string.IsNullOrWhiteSpace(b.Label) ? "" : b.Label;
        TextRenderer.DrawText(g, label, Theme.Strong, new Rectangle((int)(r.X + 8 * s), (int)(r.Bottom - 38 * s), (int)(r.Width - 16 * s), (int)(24 * s)), Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    /// <summary>The button's picture, or its built-in glyph (on a coloured tile when compact).</summary>
    public static void DrawIcon(Graphics g, DeckFile.Button b, RectangleF r, float s, bool compact)
    {
        var color = Theme.ParseHex(b.Color);
        if (compact)
        {
            var tint = color is { } c ? Theme.Mix(Theme.Hover, c, 0.3f) : Theme.Hover;
            Theme.FillRounded(g, tint, r, r.Width * 0.27f);
        }
        if (Picture(b) is { } bmp)
        {
            var inset = compact ? r.Width * 0.18f : 0;
            var dst = RectangleF.Inflate(r, -inset, -inset);
            var mode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(bmp, dst);
            g.InterpolationMode = mode;
            return;
        }
        var name = b.Icon is { } i && !DeckFile.IsFileIcon(i) ? i : DeckFile.FallbackIcon(b);
        var muted = b.Action.Type == "micMute";
        var fore = compact ? (color ?? Theme.Text) : muted ? Theme.Text : Color.FromArgb(235, 235, 240);
        TextRenderer.DrawText(g, Theme.Glyph.ForIcon(name), Theme.Icons(compact ? 12f : 24f), Rectangle.Round(r), fore,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    /// <summary>Picture file named by "icon", or the program the button opens; cached; null if none.</summary>
    private static Bitmap? Picture(DeckFile.Button b)
    {
        var path = DeckFile.IsFileIcon(b.Icon) ? b.Icon
            : b.Icon is null && b.Action.Type == "open" && b.Action.Target?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true ? b.Action.Target
            : null;
        if (path is null) return null;
        path = Environment.ExpandEnvironmentVariables(path.Trim('"'));
        if (Pictures.TryGetValue(path, out var cached)) return cached;
        Bitmap? bmp = null;
        try
        {
            if (File.Exists(path))
            {
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp")
                {
                    using var img = Image.FromFile(path);
                    bmp = new Bitmap(img);
                }
                else if (ext == ".ico")
                {
                    using var ico = new Icon(path, 64, 64);
                    bmp = ico.ToBitmap();
                }
                else
                {
                    using var ico = Icon.ExtractIcon(path, 0, 64) ?? Icon.ExtractAssociatedIcon(path);
                    bmp = ico?.ToBitmap();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            bmp = null;
        }
        // Only hits are remembered: a path being typed, or a program installed later, is looked at again.
        if (bmp is not null) Pictures[path] = bmp;
        return bmp;
    }
}
