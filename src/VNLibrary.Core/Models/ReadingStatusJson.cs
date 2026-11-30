using System.Text.Json;
using System.Text.Json.Serialization;

namespace VNLibrary.Core.Models;

/// <summary>
/// v1.15 reading status on disk. Writes the v1.5 names ("NotStarted", "Reading", "OnHold", "Completed") so a library saved by
/// this version still opens in older builds (which reject unknown enum names and would otherwise fall back to an empty
/// library). Reads those names, the v1.15 names ("PlanToRead", "Finished"), numbers, and treats anything unknown as no status.
/// Applied to the property: a property converter takes precedence over the options' JsonStringEnumConverter.
/// </summary>
public sealed class ReadingStatusJson : JsonConverter<ReadingStatus?>
{
    public override bool HandleNull => true;

    public override ReadingStatus? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) { reader.Skip(); return null; }
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int n)) return Enum.IsDefined(typeof(ReadingStatus), n) ? (ReadingStatus)n : null;
        if (reader.TokenType != JsonTokenType.String) return null;
        return FromName(reader.GetString());
    }

    public static ReadingStatus? FromName(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "reading" => ReadingStatus.Reading,
        "onhold" or "on hold" or "on_hold" => ReadingStatus.OnHold,
        "completed" or "finished" => ReadingStatus.Finished,
        "notstarted" or "not started" or "plantoread" or "plan to read" => ReadingStatus.PlanToRead,
        _ => null,
    };

    public static string ToName(ReadingStatus s) => s switch
    {
        ReadingStatus.PlanToRead => "NotStarted",
        ReadingStatus.Reading => "Reading",
        ReadingStatus.OnHold => "OnHold",
        _ => "Completed",
    };

    public override void Write(Utf8JsonWriter writer, ReadingStatus? value, JsonSerializerOptions options)
    {
        if (value is { } s) writer.WriteStringValue(ToName(s));
        else writer.WriteNullValue();
    }
}
