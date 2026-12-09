using System.Text.Json;

namespace DexPanel.Agent.Configuration;

/// <summary>
/// Optional dashboard defaults: dashboard.json next to agent.json. Served as-is (after a JSON
/// sanity check) to the paired phone, which validates every key itself and applies its own
/// on-device changes on top. Edit the file and reload the page — no rebuild needed.
/// </summary>
public sealed class DashboardConfigFile(string path)
{
    public const int MaxBytes = 16 * 1024;

    public string Path { get; } = path;

    public enum Status { Ok, Missing, Invalid }

    /// <summary>Returns the file's JSON object, or why it can't be used.</summary>
    public (Status Status, byte[]? Json, string? Error) Read()
    {
        try
        {
            var info = new FileInfo(Path);
            if (!info.Exists) return (Status.Missing, null, null);
            if (info.Length > MaxBytes) return (Status.Invalid, null, $"larger than {MaxBytes} bytes");

            var bytes = File.ReadAllBytes(Path);
            return Validate(bytes);
        }
        catch (IOException ex) { return (Status.Invalid, null, ex.Message); }
        catch (UnauthorizedAccessException ex) { return (Status.Invalid, null, ex.Message); }
    }

    public static (Status, byte[]?, string?) Validate(byte[] bytes)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                MaxDepth = 8,
            });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return (Status.Invalid, null, "the top level must be a JSON object");

            // Re-serialise: strips comments/trailing commas so the phone gets strict JSON.
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms)) doc.RootElement.WriteTo(w);
            return (Status.Ok, ms.ToArray(), null);
        }
        catch (JsonException ex)
        {
            return (Status.Invalid, null, ex.Message);
        }
    }
}
