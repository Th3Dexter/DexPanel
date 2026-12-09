using System.Text.Json;
using DexPanel.Contracts;

namespace DexPanel.Agent.WebSockets;

public abstract record ClientMessage;
public sealed record AuthClientMessage(string Token, string ClientId) : ClientMessage;
public sealed record PongClientMessage(long Ts) : ClientMessage;
public sealed record MediaCommandClientMessage(string Action, long? PositionMs, bool? Shuffle, string? Repeat) : ClientMessage;
public sealed record VolumeClientMessage(string Target, int? Volume, bool? Muted) : ClientMessage;
public sealed record SubscribeClientMessage(bool Levels) : ClientMessage;
public sealed record DeckPressClientMessage(string Button) : ClientMessage;
public sealed record EndProcessClientMessage(string Name) : ClientMessage;
/// <param name="Id">The notification to dismiss; null = clear all.</param>
public sealed record NotificationClientMessage(string? Id) : ClientMessage;
/// <summary>Asks for the hardware summary; optionally turns game testing on/off or drops a game's test first.</summary>
public sealed record HardwareRequestClientMessage(bool? GameTesting, string? ResetGame) : ClientMessage;

/// <summary>
/// Strict validator for client → server messages. Anything unexpected (unknown type, unknown or
/// missing property, wrong JSON type, wrong schema version, oversize) is rejected.
/// </summary>
public static class ClientMessageParser
{
    private const int MaxClientIdLength = 64;
    private const int MinClientIdLength = 8;

    public readonly record struct Result(ClientMessage? Message, string? ErrorCode, string? Error)
    {
        public bool Ok => Message is not null;
        public static Result Success(ClientMessage m) => new(m, null, null);
        public static Result Fail(string code, string error) => new(null, code, error);
    }

    public static Result Parse(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length == 0 || utf8.Length > Protocol.MaxClientMessageBytes)
            return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Message is empty or too large.");

        int? v = null;
        string? type = null, token = null, clientId = null, action = null, repeat = null, target = null, button = null;
        long? ts = null, positionMs = null;
        int? volume = null;
        bool? shuffle = null, muted = null, levels = null, gameTesting = null;

        try
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = 2 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Message must be a JSON object.");

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                if (reader.TokenType != JsonTokenType.PropertyName)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Malformed object.");

                var name = reader.GetString();
                if (!reader.Read())
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Truncated message.");

                switch (name)
                {
                    case "v" when reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var vv) && v is null:
                        v = vv; break;
                    case "type" when reader.TokenType == JsonTokenType.String && type is null:
                        type = reader.GetString(); break;
                    case "token" when reader.TokenType == JsonTokenType.String && token is null:
                        token = reader.GetString(); break;
                    case "clientId" when reader.TokenType == JsonTokenType.String && clientId is null:
                        clientId = reader.GetString(); break;
                    case "ts" when reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var t) && ts is null:
                        ts = t; break;
                    case "action" when reader.TokenType == JsonTokenType.String && action is null:
                        action = reader.GetString(); break;
                    case "positionMs" when reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var pm) && positionMs is null:
                        positionMs = pm; break;
                    case "shuffle" when IsBool(reader.TokenType) && shuffle is null:
                        shuffle = reader.GetBoolean(); break;
                    case "repeat" when reader.TokenType == JsonTokenType.String && repeat is null:
                        repeat = reader.GetString(); break;
                    case "target" when reader.TokenType == JsonTokenType.String && target is null:
                        target = reader.GetString(); break;
                    case "volume" when reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var vol) && volume is null:
                        volume = vol; break;
                    case "muted" when IsBool(reader.TokenType) && muted is null:
                        muted = reader.GetBoolean(); break;
                    case "levels" when IsBool(reader.TokenType) && levels is null:
                        levels = reader.GetBoolean(); break;
                    case "button" when reader.TokenType == JsonTokenType.String && button is null:
                        button = reader.GetString(); break;
                    case "gameTesting" when IsBool(reader.TokenType) && gameTesting is null:
                        gameTesting = reader.GetBoolean(); break;
                    default:
                        return Result.Fail(Protocol.ErrorCodes.InvalidMessage, $"Unexpected or duplicate property '{name}'.");
                }
            }

            // Nothing may follow the root object.
            if (reader.Read())
                return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Trailing data after message.");
        }
        catch (JsonException)
        {
            return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Message is not valid JSON.");
        }

        if (v != Protocol.SchemaVersion)
            return Result.Fail(Protocol.ErrorCodes.UnsupportedVersion, $"Schema version must be {Protocol.SchemaVersion}.");

        // Properties that belong to the media/volume/subscribe messages.
        var hasMediaProps = action is not null || positionMs is not null || shuffle is not null || repeat is not null;
        var hasVolumeProps = target is not null || volume is not null || muted is not null;
        var hasBaseProps = token is not null || clientId is not null || ts is not null || button is not null;
        if (gameTesting is not null && type != HwProtocol.Request)
            return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "'gameTesting' belongs to hwRequest only.");

        switch (type)
        {
            case Protocol.MessageTypes.Auth:
                if (hasMediaProps || hasVolumeProps || levels is not null || button is not null) return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "auth requires exactly 'token' and 'clientId'.");
                if (token is null || clientId is null || ts is not null)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "auth requires exactly 'token' and 'clientId'.");
                if (!IsValidClientId(clientId))
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "clientId must be 8-64 characters of [A-Za-z0-9_-].");
                return Result.Success(new AuthClientMessage(token, clientId));

            case Protocol.MessageTypes.Pong:
                if (hasMediaProps || hasVolumeProps || levels is not null || button is not null) return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "pong requires exactly 'ts'.");
                if (ts is null || token is not null || clientId is not null)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "pong requires exactly 'ts'.");
                return Result.Success(new PongClientMessage(ts.Value));

            case MediaProtocol.MediaCommand:
                if (hasBaseProps || hasVolumeProps || levels is not null || action is null)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "media requires 'action' and only its own parameter.");
                return ParseMediaCommand(action, positionMs, shuffle, repeat);

            case MediaProtocol.Volume:
                if (hasBaseProps || hasMediaProps || levels is not null || target is null || (volume is null) == (muted is null))
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "volume requires 'target' and exactly one of 'volume' or 'muted'.");
                if (!IsValidAppId(target))
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Invalid volume target.");
                if (volume is < 0 or > 100)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "volume must be 0-100.");
                return Result.Success(new VolumeClientMessage(target, volume, muted));

            case MediaProtocol.DeckPress:
                if (token is not null || clientId is not null || ts is not null || hasMediaProps || hasVolumeProps || levels is not null || button is null)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "deck requires exactly 'button'.");
                return IsValidAppId(button)
                    ? Result.Success(new DeckPressClientMessage(button))
                    : Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Invalid button id.");

            case MediaProtocol.Notification:
                if (token is not null || clientId is not null || ts is not null || button is not null || positionMs is not null || shuffle is not null
                    || repeat is not null || volume is not null || muted is not null || levels is not null)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "notification takes only 'action' and 'target'.");
                if (action == MediaProtocol.Actions.ClearNotifications && target is null)
                    return Result.Success(new NotificationClientMessage(null));
                if (action == MediaProtocol.Actions.DismissNotification && target is not null && IsValidNotificationId(target))
                    return Result.Success(new NotificationClientMessage(target));
                return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "notification requires action 'clear', or 'dismiss' with a notification id.");

            case MediaProtocol.EndProcess:
                if (token is not null || clientId is not null || ts is not null || button is not null || hasMediaProps || volume is not null || muted is not null || levels is not null || target is null)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "endProcess requires exactly 'target'.");
                return IsValidProcessName(target)
                    ? Result.Success(new EndProcessClientMessage(target))
                    : Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Invalid process name.");

            case HwProtocol.Request:
                if (hasBaseProps || hasMediaProps || volume is not null || muted is not null || levels is not null)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "hwRequest takes only 'gameTesting' and 'target' (a game to test again).");
                if (target is not null && !DexPanel.Monitoring.Inventory.GameTests.IsValidId(target))
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Invalid game id.");
                return Result.Success(new HardwareRequestClientMessage(gameTesting, target));

            case MediaProtocol.Subscribe:
                if (hasBaseProps || hasMediaProps || hasVolumeProps || levels is null)
                    return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "subscribe requires exactly 'levels'.");
                return Result.Success(new SubscribeClientMessage(levels.Value));

            default:
                return Result.Fail(Protocol.ErrorCodes.InvalidMessage, "Unknown message type.");
        }
    }

    private static readonly TimeSpan MaxSeek = TimeSpan.FromHours(24);

    private static Result ParseMediaCommand(string action, long? positionMs, bool? shuffle, string? repeat)
    {
        static Result Bad(string why) => Result.Fail(Protocol.ErrorCodes.InvalidMessage, why);
        switch (action)
        {
            case MediaProtocol.Actions.PlayPause or MediaProtocol.Actions.Next or MediaProtocol.Actions.Previous:
                return positionMs is null && shuffle is null && repeat is null
                    ? Result.Success(new MediaCommandClientMessage(action, null, null, null))
                    : Bad($"{action} takes no parameters.");
            case MediaProtocol.Actions.Seek:
                return positionMs is { } p && p >= 0 && p <= (long)MaxSeek.TotalMilliseconds && shuffle is null && repeat is null
                    ? Result.Success(new MediaCommandClientMessage(action, p, null, null))
                    : Bad("seek requires 'positionMs' (0 to 24 h).");
            case MediaProtocol.Actions.Shuffle:
                return shuffle is not null && positionMs is null && repeat is null
                    ? Result.Success(new MediaCommandClientMessage(action, null, shuffle, null))
                    : Bad("shuffle requires 'shuffle'.");
            case MediaProtocol.Actions.Repeat:
                return repeat is MediaProtocol.RepeatModes.None or MediaProtocol.RepeatModes.Track or MediaProtocol.RepeatModes.List
                       && positionMs is null && shuffle is null
                    ? Result.Success(new MediaCommandClientMessage(action, null, null, repeat))
                    : Bad("repeat requires 'repeat' (none, track or list).");
            default:
                return Bad("Unknown media action.");
        }
    }

    private static bool IsBool(JsonTokenType t) => t is JsonTokenType.True or JsonTokenType.False;

    /// <summary>"master" or an application id: 1-64 characters of [a-z0-9._-].</summary>
    public static bool IsValidAppId(string id)
    {
        if (id.Length is < 1 or > 64) return false;
        foreach (var c in id)
        {
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-')) return false;
        }
        return true;
    }

    /// <summary>A process name as shown in the list: 1-64 characters of letters, digits, space and ._-()+</summary>
    public static bool IsValidProcessName(string name)
    {
        if (name.Length is < 1 or > 64 || name.Trim().Length != name.Length) return false;
        foreach (var c in name)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '_' or '-' or '(' or ')' or '+')) return false;
        }
        return true;
    }

    /// <summary>Notification ids as the companion makes them: hex digits and one dash, up to 40 characters.</summary>
    public static bool IsValidNotificationId(string id) =>
        id.Length is >= 3 and <= 40 && id.Count(c => c == '-') == 1 && id.All(c => char.IsAsciiHexDigitLower(c) || char.IsAsciiDigit(c) || c == '-');

    public static bool IsValidClientId(string id)
    {
        if (id.Length is < MinClientIdLength or > MaxClientIdLength) return false;
        foreach (var c in id)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return false;
        }
        return true;
    }
}
