using System.Text;
using System.Text.Json;
using DexPanel.Contracts;
using Microsoft.Data.Sqlite;

namespace DexPanel.Companion;

/// <summary>
/// Windows notifications for the phone. Windows keeps the notifications it shows (the ones in the
/// notification centre) in a database in the user's profile; this reads new ones every few
/// seconds, read-only. It keeps its own history (the newest <see cref="Keep"/>, saved in the
/// DexPanel folder), so dismissing a notification on the PC doesn't take it off the phone.
/// Dismissing on the phone removes it here and also asks Windows to remove it from the
/// notification centre; Windows may refuse that for other apps' notifications.
/// Notifications with "Do not disturb" on, or from apps whose notifications are turned off in
/// Windows Settings, never reach the database and so don't appear either.
/// </summary>
internal sealed class NotificationSource
{
    private const int Keep = 60;
    private const int FirstLoad = 30;
    private const int KeepPictures = 30;

    private static readonly string DbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Notifications", "wpndatabase.db");
    private static readonly string HistoryPath = Path.Combine(CompanionLog.Folder, "notifications.json");

    private readonly List<PcNotification> _history = [];
    private readonly Dictionary<string, PipeImage> _pictures = new(StringComparer.Ordinal);
    private long _lastId = -1;
    private readonly Lock _gate = new();
    private bool _tagColumns = true;
    /// <summary>Where each notification lives in Windows (app, tag, group), to remove it there too.</summary>
    private readonly Dictionary<string, (string AppId, string? Tag, string? Group)> _windowsKeys = new(StringComparer.Ordinal);
    private bool _loggedError;

    public NotificationSource()
    {
        try
        {
            if (File.Exists(HistoryPath)
                && JsonSerializer.Deserialize(File.ReadAllText(HistoryPath), ContractsJsonContext.Default.NotificationsMessage) is { } saved)
                _history.AddRange(saved.Items.Where(n => n is not null).Take(Keep));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CompanionLog.Write("Notification history", ex);
        }
    }

    public NotificationsMessage BuildMessage()
    {
        lock (_gate) return new(Protocol.SchemaVersion, MediaProtocol.Notifications, [.. _history]);
    }

    /// <summary>Removes one notification (here and, if Windows allows, from its notification centre).</summary>
    public bool Dismiss(string id)
    {
        (string AppId, string? Tag, string? Group) key;
        bool hasKey;
        lock (_gate)
        {
            if (_history.RemoveAll(n => n.Id == id) == 0) return false;
            _pictures.Remove("notif-" + id);
            hasKey = _windowsKeys.Remove(id, out key);
            SaveLocked();
        }
        if (hasKey) RemoveFromWindows(key.AppId, key.Tag, key.Group);
        return true;
    }

    /// <summary>Removes every notification from the phone, and the ones Windows lets us from its centre.</summary>
    public bool ClearAll()
    {
        List<(string AppId, string? Tag, string? Group)> keys;
        lock (_gate)
        {
            if (_history.Count == 0) return false;
            _history.Clear();
            _pictures.Clear();
            keys = [.. _windowsKeys.Values];
            _windowsKeys.Clear();
            SaveLocked();
        }
        foreach (var k in keys) RemoveFromWindows(k.AppId, k.Tag, k.Group);
        return true;
    }

    private static void RemoveFromWindows(string appId, string? tag, string? group)
    {
        if (string.IsNullOrEmpty(tag)) return; // Windows can only remove a tagged notification
        try
        {
            var history = Windows.UI.Notifications.ToastNotificationManager.History;
            if (string.IsNullOrEmpty(group)) history.Remove(tag, string.Empty, appId);
            else history.Remove(tag, group, appId);
        }
        catch (Exception ex)
        {
            // Typically "access denied": Windows lets an app remove only its own notifications.
            CompanionLog.Write($"Removing a {appId} notification from Windows", ex);
        }
    }

    /// <summary>Pictures of the notifications that have one (to send again to a restarted agent).</summary>
    public IReadOnlyCollection<PipeImage> Pictures
    {
        get { lock (_gate) return [.. _pictures.Values]; }
    }

    /// <summary>Reads new notifications. Returns the pictures that came with them; changed = history changed.</summary>
    public (bool Changed, List<PipeImage> NewPictures) Poll()
    {
        var pictures = new List<PipeImage>();
        List<Row> rows;
        try
        {
            rows = Read();
            _loggedError = false;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (!_loggedError) CompanionLog.Write("Reading Windows notifications", ex);
            _loggedError = true;
            return (false, pictures);
        }
        if (rows.Count == 0) return (false, pictures);

        lock (_gate) return Add(rows, pictures);
    }

    private (bool Changed, List<PipeImage> NewPictures) Add(List<Row> rows, List<PipeImage> pictures)
    {
        var known = _history.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var added = new List<PcNotification>();
        foreach (var r in rows)
        {
            _lastId = Math.Max(_lastId, r.DbId);
            var id = $"{r.DbId:x}-{r.Arrival:x}";
            if (known.Contains(id) || Toasts.Parse(r.Xml) is not { } c) continue;

            var app = Toasts.AppName(r.AppId);
            var source = Toasts.IsBrowser(app) ? Toasts.SiteName(c.Attribution) : null;
            PipeImage? picture = null;
            if (c.Image is { } path)
            {
                try { picture = DeckSource.LoadPicture("notif-" + id, path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { picture = null; }
            }
            if (picture is not null)
            {
                _pictures[picture.Id] = picture;
                pictures.Add(picture);
            }
            var time = DateTimeOffset.FromFileTime(r.Arrival).ToUnixTimeMilliseconds();
            added.Add(new PcNotification(id, app, source, c.Title, c.Body, time, picture is not null));
            _windowsKeys[id] = (r.AppId, r.Tag, r.Group);
        }
        if (added.Count == 0) return (false, pictures);

        _history.InsertRange(0, added.OrderByDescending(n => n.Time));
        if (_history.Count > Keep) _history.RemoveRange(Keep, _history.Count - Keep);
        var keepIds = _history.Take(KeepPictures).Select(n => "notif-" + n.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var old in _pictures.Keys.Where(k => !keepIds.Contains(k)).ToList()) _pictures.Remove(old);
        var keepKeys = _history.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var old in _windowsKeys.Keys.Where(k => !keepKeys.Contains(k)).ToList()) _windowsKeys.Remove(old);
        SaveLocked();
        return (true, pictures);
    }

    private sealed record Row(long DbId, string AppId, string Xml, long Arrival, string? Tag, string? Group);

    private List<Row> Read()
    {
        if (!File.Exists(DbPath)) return [];
        try
        {
            return Query(DbPath);
        }
        catch (SqliteException)
        {
            // Busy or locked by Windows: read a copy instead.
            var dir = Path.Combine(Path.GetTempPath(), "DexPanel-wpn");
            Directory.CreateDirectory(dir);
            var copy = Path.Combine(dir, "wpndatabase.db");
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var src = DbPath + suffix;
                if (File.Exists(src)) CopyShared(src, copy + suffix);
                else if (File.Exists(copy + suffix)) File.Delete(copy + suffix);
            }
            return Query(copy);
        }
    }

    private static void CopyShared(string from, string to)
    {
        using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    private List<Row> Query(string path)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 2 }.ToString();
        using var db = new SqliteConnection(cs);
        db.Open();
        if (_lastId > 0)
        {
            // Windows sometimes starts the database over (ids restart): read from the start again.
            using var max = db.CreateCommand();
            max.CommandText = "SELECT MAX(Id) FROM Notification";
            if (max.ExecuteScalar() is not long m || m < _lastId) _lastId = 0;
        }
        using var cmd = db.CreateCommand();
        var first = _lastId < 0;
        cmd.CommandText = $"""
            SELECT n.Id, h.PrimaryId, n.Payload, n.ArrivalTime, {(_tagColumns ? "n.Tag, n.\"Group\"" : "NULL, NULL")}
            FROM Notification n JOIN NotificationHandler h ON n.HandlerId = h.RecordId
            WHERE n.Type = 'toast' {(first ? "" : "AND n.Id > $last")}
            ORDER BY n.Id {(first ? "DESC" : "ASC")}
            LIMIT {(first ? FirstLoad : 200)}
            """;
        if (!first) cmd.Parameters.AddWithValue("$last", _lastId);
        var rows = new List<Row>();
        SqliteDataReader r;
        try
        {
            r = cmd.ExecuteReader();
        }
        catch (SqliteException ex) when (_tagColumns && ex.Message.Contains("no such column", StringComparison.OrdinalIgnoreCase))
        {
            // An older Windows without Tag/Group: read without them (dismissing then stays on the phone).
            _tagColumns = false;
            return Query(path);
        }
        using var reader = r;
        while (r.Read())
        {
            if (r.IsDBNull(0) || r.IsDBNull(1) || r.IsDBNull(2)) continue;
            var payload = r.GetValue(2) switch
            {
                byte[] b => Encoding.UTF8.GetString(b),
                string s => s,
                _ => null,
            };
            if (payload is null) continue;
            rows.Add(new Row(r.GetInt64(0), r.GetString(1), payload, r.IsDBNull(3) ? 0 : r.GetInt64(3), Text(r, 4), Text(r, 5)));
        }
        if (first && rows.Count == 0) _lastId = 0;
        return rows;
    }

    private static string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetValue(i) switch
    {
        string s => s,
        byte[] b => Encoding.UTF8.GetString(b),
        var o => Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture),
    };

    private void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(CompanionLog.Folder);
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(BuildMessage(), ContractsJsonContext.Default.NotificationsMessage));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CompanionLog.Write("Saving notification history", ex);
        }
    }
}
