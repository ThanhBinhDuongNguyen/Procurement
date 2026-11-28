using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Procurement.Api;

// REST Int64 values are strings. Legacy JSON numbers are accepted only in the JS safe range.
public sealed class MinorAmountStringConverter : JsonConverter<long>
{
    private const long SafeInteger = 9007199254740991;
    public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var number) && number >= -SafeInteger && number <= SafeInteger) return number;
        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString();
            if (raw is not null && raw.Length > 0 && raw.Trim() == raw && long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)) return value;
        }
        throw new JsonException("Int64 minor amount must be an integer string; numeric compatibility is limited to safe integers.");
    }
    public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
}
