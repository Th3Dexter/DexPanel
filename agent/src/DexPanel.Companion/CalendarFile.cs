using System.Text.Json;
using System.Text.Json.Serialization;

namespace DexPanel.Companion;

/// <summary>
/// The calendars shown on the phone: %LOCALAPPDATA%\DexPanel\calendars.json, edited in the
/// DexPanel app. Each is an iCal link (the "secret address" Google Calendar, Outlook.com and iCloud
/// give for a calendar), so it stays on this PC.
/// </summary>
internal static class CalendarFile
{
    public sealed record Link(string Name, string Url, string? Color);

    public sealed record FileModel(List<Link?>? Calendars);

    public const int MaxCalendars = 8;

    public static string FilePath { get; } = Path.Combine(CompanionLog.Folder, "calendars.json");

    /// <summary>Colours given to new calendars in turn.</summary>
    public static readonly string[] Colors = ["#0A84FF", "#30D158", "#FF9F0A", "#BF5AF2", "#FF375F", "#64D2FF", "#FFD60A", "#5E5CE6"];

    public static List<Link> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            var model = JsonSerializer.Deserialize(File.ReadAllText(FilePath), CalendarJsonContext.Default.FileModel);
            return [.. (model?.Calendars ?? []).OfType<Link>().Where(l => !string.IsNullOrWhiteSpace(l.Url)).Take(MaxCalendars)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CompanionLog.Write("calendars.json", ex);
            return [];
        }
    }

    public static void Save(IEnumerable<Link> links)
    {
        Directory.CreateDirectory(CompanionLog.Folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new FileModel([.. links]), CalendarJsonContext.Default.FileModel));
        File.Move(tmp, FilePath, overwrite: true);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    PropertyNameCaseInsensitive = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CalendarFile.FileModel))]
internal sealed partial class CalendarJsonContext : JsonSerializerContext;
