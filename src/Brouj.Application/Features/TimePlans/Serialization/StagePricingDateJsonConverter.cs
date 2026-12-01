using System.Text.Json;
using System.Text.Json.Serialization;

namespace Brouj.Application.Features.TimePlans.Serialization;

public sealed class StagePricingDateJsonConverter : JsonConverter<DateTimeOffset?>
{
    public override bool HandleNull => true;

    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String &&
            reader.TryGetDateTimeOffset(out var date) &&
            reader.GetString() is { Length: >= 17 } text &&
            (text.EndsWith('Z') || text[^6] is '+' or '-'))
        {
            return date;
        }

        throw new JsonException("Pricing date must be an ISO timestamp with an explicit offset.");
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value is DateTimeOffset date)
            JsonSerializer.Serialize(writer, date, options);
        else
            writer.WriteNullValue();
    }
}
