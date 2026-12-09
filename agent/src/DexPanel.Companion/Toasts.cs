using System.Xml.Linq;

namespace DexPanel.Companion;

/// <summary>
/// Reading Windows notifications (toasts): their XML and who sent them. Pure code, also tested.
/// </summary>
internal static class Toasts
{
    /// <param name="Attribution">For browser notifications the site, e.g. "www.youtube.com".</param>
    /// <param name="Image">The sender's picture (avatar, site icon): a local file path, or null.</param>
    public sealed record Content(string Title, string? Body, string? Attribution, string? Image);

    /// <summary>The texts of a toast: first line is the title, the rest the body.</summary>
    public static Content? Parse(string xml)
    {
        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch (System.Xml.XmlException) { return null; }

        var binding = doc.Descendants("binding").FirstOrDefault(b => (string?)b.Attribute("template") == "ToastGeneric")
            ?? doc.Descendants("binding").FirstOrDefault();
        if (binding is null) return null;

        var texts = binding.Elements("text")
            .Where(t => t.Attribute("placement") is null && t.Attribute("hint-callScenarioCenterAlign") is null)
            .Select(t => Clean(t.Value))
            .Where(t => t.Length > 0)
            .ToList();
        if (texts.Count == 0) return null;

        var attribution = binding.Elements("text").FirstOrDefault(t => (string?)t.Attribute("placement") == "attribution")?.Value;
        var image = binding.Elements("image")
            .OrderByDescending(i => (string?)i.Attribute("placement") == "appLogoOverride")
            .Select(i => LocalPath((string?)i.Attribute("src")))
            .FirstOrDefault(p => p is not null);

        return new Content(texts[0], texts.Count > 1 ? string.Join(" · ", texts.Skip(1)) : null,
            string.IsNullOrWhiteSpace(attribution) ? null : attribution.Trim(), image);
    }

    private static string Clean(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Only pictures on this PC (file:/// or a plain path); web addresses aren't fetched.</summary>
    internal static string? LocalPath(string? src)
    {
        if (string.IsNullOrWhiteSpace(src)) return null;
        if (src.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(src, UriKind.Absolute, out var u) ? u.LocalPath : null;
        return src.Length > 3 && char.IsAsciiLetter(src[0]) && src[1] == ':' && src[2] == '\\' ? src : null;
    }

    private static readonly (string Match, string Name)[] Apps =
    [
        ("discord", "Discord"), ("spotify", "Spotify"), ("steam", "Steam"), ("chrome", "Chrome"),
        ("msedge", "Edge"), ("microsoftedge", "Edge"), ("firefox", "Firefox"), ("opera", "Opera"), ("brave", "Brave"),
        ("teams", "Teams"), ("outlook", "Outlook"), ("whatsapp", "WhatsApp"), ("telegram", "Telegram"),
        ("signal", "Signal"), ("slack", "Slack"), ("messenger", "Messenger"), ("xbox", "Xbox"),
        ("epicgames", "Epic Games"), ("battle.net", "Battle.net"), ("obs", "OBS"), ("nvidia", "NVIDIA"),
        ("windows.defender", "Windows Security"), ("securityhealth", "Windows Security"), ("windowsupdate", "Windows Update"),
    ];

    /// <summary>A readable name for the app that sent a notification, from its Windows app id.</summary>
    public static string AppName(string appId)
    {
        var id = appId.ToLowerInvariant();
        foreach (var (match, name) in Apps)
            if (id.Contains(match, StringComparison.Ordinal)) return name;
        // "Publisher.App_hash!App" or "C:\…\app.exe": take the most telling part.
        var part = appId.Split('!')[0];
        if (part.Contains('\\', StringComparison.Ordinal)) part = Path.GetFileNameWithoutExtension(part);
        part = part.Split('_')[0];
        part = part.Split('.').LastOrDefault(p => p.Length > 0) ?? part;
        return part.Length is > 0 and <= 40 ? part : "App";
    }

    public static bool IsBrowser(string app) => app is "Chrome" or "Edge" or "Firefox" or "Opera" or "Brave";

    private static readonly (string Host, string Name)[] Sites =
    [
        ("youtube.com", "YouTube"), ("twitch.tv", "Twitch"), ("kick.com", "Kick"), ("x.com", "X"), ("twitter.com", "X"),
        ("reddit.com", "Reddit"), ("facebook.com", "Facebook"), ("instagram.com", "Instagram"), ("discord.com", "Discord"),
        ("web.whatsapp.com", "WhatsApp"), ("messenger.com", "Messenger"), ("mail.google.com", "Gmail"),
        ("calendar.google.com", "Google Calendar"), ("outlook.live.com", "Outlook"), ("github.com", "GitHub"),
    ];

    /// <summary>"www.youtube.com" → "YouTube"; unknown sites keep their host without "www.".</summary>
    public static string? SiteName(string? attribution)
    {
        if (string.IsNullOrWhiteSpace(attribution)) return null;
        var host = attribution.Trim().ToLowerInvariant();
        if (Uri.TryCreate(host.Contains("://", StringComparison.Ordinal) ? host : "https://" + host, UriKind.Absolute, out var u)) host = u.Host;
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        foreach (var (h, name) in Sites)
            if (host == h || host.EndsWith("." + h, StringComparison.Ordinal)) return name;
        return host.Length is > 0 and <= 40 ? host : null;
    }
}
