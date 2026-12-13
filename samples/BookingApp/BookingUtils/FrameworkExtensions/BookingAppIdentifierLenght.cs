using System.Text.Json.Serialization;

namespace BookingUtils.FrameworkExtensions;

/// <summary>
/// Limits the length of an identifier read from the sample's JSON files, through
/// <see cref="ConstrainedLenghtStringConverter"/>. A limit of 0 means no limit on that side.
/// </summary>
/// <param name="min">The shortest allowed length; 0 for none.</param>
/// <param name="max">The longest allowed length; 0 for none.</param>
public class BookingAppIdentifierLenght(uint min, uint max) : JsonConverterAttribute
{
    private readonly uint _minimumLenght = min;
    private readonly uint _maximumLenght = max;

    public override JsonConverter CreateConverter(Type typeToConvert)
    {
        if (typeToConvert != typeof(string))
        {
            throw new ArgumentException(
                $"This converter only works with string type but it was used on {typeToConvert.Name}.");
        }

        return new ConstrainedLenghtStringConverter(_minimumLenght, _maximumLenght);
    }
}
