using System.Text.Json;
using Procurement.Api;

namespace Procurement.Tests;

public sealed class MoneyWireTests
{
    private static JsonSerializerOptions Options() { var options = new JsonSerializerOptions(); options.Converters.Add(new MinorAmountStringConverter()); return options; }
    [Theory]
    [InlineData("9223372036854775807")]
    [InlineData("-9223372036854775808")]
    [InlineData("9007199254740993")]
    [InlineData("0")]
    public void Minor_amount_strings_roundtrip_without_double_precision_loss(string value)
    {
        var wire = JsonSerializer.Serialize(value); var parsed = JsonSerializer.Deserialize<long>(wire, Options());
        Assert.Equal(value, parsed.ToString(System.Globalization.CultureInfo.InvariantCulture)); Assert.Equal(wire, JsonSerializer.Serialize(parsed, Options()));
    }
    [Theory]
    [InlineData("9007199254740992")]
    [InlineData("1.2")]
    [InlineData("\"9223372036854775808\"")]
    [InlineData("\"1e3\"")]
    [InlineData("\" 12\"")]
    public void Unsafe_numbers_fractions_and_invalid_integer_strings_are_rejected(string wire) => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<long>(wire, Options()));
    [Fact] public void Safe_legacy_integer_remains_compatible() => Assert.Equal(100, JsonSerializer.Deserialize<long>("100", Options()));
}
