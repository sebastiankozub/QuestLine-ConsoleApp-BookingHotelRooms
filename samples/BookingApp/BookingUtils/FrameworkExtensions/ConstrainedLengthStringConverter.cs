using System.Text.Json.Serialization;
using System.Text.Json;

namespace BookingUtils.FrameworkExtensions;

public class ConstrainedLengthStringConverter(uint min, uint max) : JsonConverter<string>
{
    private readonly uint _minimumLength = min;
    private readonly uint _maximumLength = max;

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException("Expected string value.");

        string value = reader.GetString() ?? throw new JsonException("String cannot be empty.");  // null is never a valid identifier

        if (_minimumLength != 0)
        {
            if (string.IsNullOrEmpty(value))
                throw new JsonException($"String has to have minimum lenght {_minimumLength}.");
            if (value.Length < _minimumLength)
                throw new JsonException($"String has to have minimum lenght {_minimumLength}.");
        }

        if (_maximumLength != 0)
        {
            if (value.Length > _maximumLength)
                throw new JsonException($"String has to have maximum lenght {_maximumLength}.");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        // not checked on write: a value outside the limits is saved and then rejected on the next load
        writer.WriteStringValue(value);
    }
}
