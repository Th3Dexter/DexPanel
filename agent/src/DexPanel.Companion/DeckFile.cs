using System.Text.Json;
using System.Text.Json.Serialization;

namespace DexPanel.Companion;

/// <summary>
/// The Stream Deck definition: %LOCALAPPDATA%\DexPanel\deck.json, edited by the user (JSON with
/// comments). Pure parsing and validation, unit-tested on any OS. Invalid buttons are skipped
/// with a reason instead of failing the whole file.
/// </summary>
internal static class DeckFile
{
    public const int MaxButtons = 10;

    public sealed record Button(string Id, string Label, string? Icon, string? Color, Action Action);

    public sealed record Action(string Type, string? Target = null, string? Args = null, string? Keys = null, string? Key = null);

    public sealed record Parsed(IReadOnlyList<Button> Buttons, IReadOnlyList<string> Problems);

    internal sealed record FileModel(List<Button?>? Buttons);

    public static readonly string[] MediaKeys = ["playPause", "next", "previous", "volumeUp", "volumeDown", "mute"];

    /// <summary>Win+P modes: second screen only, extend, duplicate, PC screen only.</summary>
    public static readonly string[] DisplayModes = ["external", "extend", "clone", "internal"];

    public static readonly string[] BuiltInIcons =
        ["app", "mic", "camera", "monitor", "folder", "gamepad", "music", "globe", "terminal", "settings",
         "activity", "message", "keyboard", "play", "next", "previous", "volume", "volume-mute", "scissors"];

    public static Parsed Parse(string json)
    {
        FileModel? model;
        try { model = JsonSerializer.Deserialize(json, DeckJsonContext.Default.FileModel); }
        catch (JsonException ex) { return new Parsed([], [$"deck.json is not valid JSON: {ex.Message}"]); }

        var buttons = new List<Button>();
        var problems = new List<string>();
        foreach (var b in model?.Buttons ?? [])
        {
            if (b is null) continue;
            var why = Validate(b, buttons);
            if (why is null) buttons.Add(b with { Label = b.Label.Trim() });
            else problems.Add($"Button '{b.Id}': {why}");
            if (buttons.Count == MaxButtons) break;
        }
        return new Parsed(buttons, problems);
    }

    private static string? Validate(Button b, List<Button> accepted)
    {
        if (string.IsNullOrEmpty(b.Id) || b.Id.Length > 40 || !b.Id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_'))
            return "id must be 1-40 characters of a-z, 0-9, - or _";
        if (accepted.Any(a => a.Id == b.Id)) return "duplicate id";
        if (string.IsNullOrWhiteSpace(b.Label)) return "label is missing";
        if (b.Color is not null && !(b.Color.Length == 7 && b.Color[0] == '#' && b.Color.Skip(1).All(char.IsAsciiHexDigit)))
            return "color must look like #1DB954";
        if (b.Action is null) return "action is missing";
        return b.Action.Type switch
        {
            "open" => string.IsNullOrWhiteSpace(b.Action.Target) ? "open needs a target" : null,
            "keys" => KeyChord.Parse(b.Action.Keys) is null ? $"keys '{b.Action.Keys}' are not understood" : null,
            "media" => MediaKeys.Contains(b.Action.Key) ? null : $"media key must be one of {string.Join(", ", MediaKeys)}",
            "micMute" => null,
            "display" => DisplayModes.Contains(b.Action.Key) ? null : $"display mode must be one of {string.Join(", ", DisplayModes)}",
            _ => $"unknown action type '{b.Action.Type}'",
        };
    }

    public const string Header = """
        // DexPanel Stream Deck buttons. Edit them in the DexPanel app (Start menu: DexPanel, Stream Deck tab),
        // or by hand; see docs\DECK.md for the format.

        """;

    /// <summary>The file as the DexPanel app saves it.</summary>
    public static string Write(IEnumerable<Button> buttons) =>
        Header + JsonSerializer.Serialize(new FileModel([.. buttons]), DeckJsonContext.Default.FileModel) + Environment.NewLine;

    /// <summary>An id for a new button: from its label, unique among the others.</summary>
    public static string NewId(string label, IEnumerable<string> taken)
    {
        var slug = new string(label.ToLowerInvariant().Select(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) ? c : '-').ToArray()).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        if (slug.Length == 0) slug = "button";
        if (slug.Length > 32) slug = slug[..32].TrimEnd('-');
        var set = taken.ToHashSet(StringComparer.Ordinal);
        var id = slug;
        for (var n = 2; set.Contains(id); n++) id = $"{slug}-{n}";
        return id;
    }

    /// <summary>
    /// All buttons as written, valid or not, for the editor (so a button with a mistake is shown
    /// and can be fixed instead of disappearing). Null when the file is not valid JSON.
    /// </summary>
    public static List<Button>? Load(string json)
    {
        try
        {
            var model = JsonSerializer.Deserialize(json, DeckJsonContext.Default.FileModel);
            return [.. (model?.Buttons ?? []).OfType<Button>().Select(b => b with
            {
                Id = b.Id ?? "",
                Label = b.Label ?? "",
                Action = b.Action ?? new Action("open"),
            })];
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Why a button would be skipped, or null when it is fine (for the editor).</summary>
    public static string? Problem(Button b, IEnumerable<Button> others) => Validate(b, [.. others]);

    /// <summary>Built-in icon shown when the button's picture is missing.</summary>
    public static string FallbackIcon(Button b) => b.Action.Type switch
    {
        "micMute" => "mic",
        "display" => "monitor",
        "keys" => "keyboard",
        "media" => b.Action.Key switch { "next" => "next", "previous" => "previous", "mute" => "volume-mute", "volumeUp" or "volumeDown" => "volume", _ => "play" },
        _ => "app",
    };

    /// <summary>True when "icon" names a file (picture) rather than a built-in icon.</summary>
    public static bool IsFileIcon(string? icon) =>
        icon is not null && (icon.Contains('\\', StringComparison.Ordinal) || icon.Contains('/', StringComparison.Ordinal) || icon.Contains('%', StringComparison.Ordinal)
                             || icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || icon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
                             || icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase));

    public const string Default = """
        // DexPanel Stream Deck: the buttons on the phone's Deck page.
        // Easiest: the DexPanel app, Stream Deck tab. Or edit and save this file; it reloads automatically.
        // Up to 10 buttons (2 rows of 5). Problems are written to companion.log next to this file.
        //
        // "icon":  a picture file (.exe, .ico or .png; %VARIABLES% work) or a built-in icon:
        //          app, mic, camera, monitor, folder, gamepad, music, globe, terminal, settings,
        //          activity, message, keyboard, play, next, previous, volume, volume-mute, scissors
        // "color": optional accent, e.g. "#5865F2"
        // "action" is one of:
        //   { "type": "open", "target": "program, file, folder, URL or app link", "args": "optional" }
        //   { "type": "keys", "keys": "Ctrl+Shift+M" }   (Ctrl, Shift, Alt, Win, A-Z, 0-9, F1-F24, ...)
        //   { "type": "media", "key": "playPause" }      (playPause, next, previous, volumeUp, volumeDown, mute)
        //   { "type": "micMute" }                        (toggles the microphone; the button shows when it's muted)
        //   { "type": "display", "key": "external" }     (like Win+P: external = second screen only, extend, clone, internal)
        {
          "buttons": [
            { "id": "explorer", "label": "Explorer", "icon": "%WINDIR%\\explorer.exe",
              "action": { "type": "open", "target": "explorer.exe" } },
            { "id": "taskmgr", "label": "Task Manager", "icon": "%WINDIR%\\System32\\Taskmgr.exe",
              "action": { "type": "open", "target": "taskmgr.exe" } },
            { "id": "mic", "label": "Microphone", "icon": "mic",
              "action": { "type": "micMute" } },
            { "id": "snip", "label": "Screenshot", "icon": "scissors",
              "action": { "type": "keys", "keys": "Win+Shift+S" } }
          ]
        }
        """;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    PropertyNameCaseInsensitive = true, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DeckFile.FileModel))]
internal sealed partial class DeckJsonContext : JsonSerializerContext;
