using System.Text.Json;
using System.Text.Json.Serialization;

namespace Brouj.Application.Features.TimePlans.Serialization;

public sealed class StagePriceJsonConverter : JsonConverter<decimal?>
{
    public override bool HandleNull => true;

    public override decimal? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetDecimal(out var price)
            ? price
            : throw new JsonException("Price must be a JSON decimal.");

    public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options)
    {
        if (value is decimal price)
            writer.WriteNumberValue(price);
        else
            writer.WriteNullValue();
    }
}
