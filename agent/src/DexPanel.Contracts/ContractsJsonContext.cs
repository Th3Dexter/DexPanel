using System.Text.Json.Serialization;

namespace DexPanel.Contracts;

/// <summary>
/// Source-generated serializer for every wire type: no reflection, fewer allocations.
/// camelCase property names, nulls written explicitly (null = sensor unavailable, never omitted).
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    WriteIndented = false)]
[JsonSerializable(typeof(HealthResponse))]
[JsonSerializable(typeof(InfoResponse))]
[JsonSerializable(typeof(HelloMessage))]
[JsonSerializable(typeof(PingMessage))]
[JsonSerializable(typeof(ErrorMessage))]
[JsonSerializable(typeof(TelemetryMessage))]
[JsonSerializable(typeof(MediaMessage))]
[JsonSerializable(typeof(AudioMessage))]
[JsonSerializable(typeof(LevelsMessage))]
[JsonSerializable(typeof(HelperMessage))]
[JsonSerializable(typeof(DeckMessage))]
[JsonSerializable(typeof(DevicesMessage))]
[JsonSerializable(typeof(NotificationsMessage))]
[JsonSerializable(typeof(CalendarMessage))]
[JsonSerializable(typeof(HungMessage))]
[JsonSerializable(typeof(EndProcessResultMessage))]
[JsonSerializable(typeof(HardwareReport))]
[JsonSerializable(typeof(PipeEnvelope))]
public sealed partial class ContractsJsonContext : JsonSerializerContext;
