using System.Text.Json;
using System.Text.Json.Serialization;

namespace Brouj.API.Serialization;

/// <summary>Return Egypt's local time and offset without changing the represented instant.</summary>
public sealed class EgyptDateTimeOffsetJsonConverter : JsonConverter<DateTimeOffset>
{
    private static readonly TimeZoneInfo EgyptTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    // Incoming values retain their supplied offset; storage and business logic remain unchanged.
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetDateTimeOffset();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(TimeZoneInfo.ConvertTime(value, EgyptTimeZone));
}
