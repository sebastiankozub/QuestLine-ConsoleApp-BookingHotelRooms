using System.Text.Json.Serialization;
using System.Text.Json;

namespace BookingUtils.FrameworkExtensions;

public class ConstrainedLenghtStringConverter(uint min, uint max) : JsonConverter<string>
{
    private readonly uint _minimumLenght = min;
    private readonly uint _maximumLenght = max;

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException("Expected string value.");

        string value = reader.GetString() ?? throw new JsonException("String cannot be empty.");  // null is never a valid identifier

        if (_minimumLenght != 0)
        {
            if (string.IsNullOrEmpty(value))
                throw new JsonException($"String has to have minimum lenght {_minimumLenght}.");
            if (value.Length < _minimumLenght)
                throw new JsonException($"String has to have minimum lenght {_minimumLenght}.");
        }

        if (_maximumLenght != 0)
        {
            if (value.Length > _maximumLenght)
                throw new JsonException($"String has to have maximum lenght {_maximumLenght}.");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        // not checked on write: a value outside the limits is saved and then rejected on the next load
        writer.WriteStringValue(value);
    }
}
