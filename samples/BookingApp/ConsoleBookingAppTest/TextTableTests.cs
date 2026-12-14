using ConsoleBookingApp;

namespace ConsoleBookingAppTest;

/// <summary>The sample's aligned columns, used by <see cref="BookingTextFormatter"/> for lists.</summary>
public class TextTableTests
{
    [Test]
    public void Of_PadsColumnsToTheWidestCell()
    {
        var text = TextTable.Of([["H1", "Hotel California", "6"], ["H22", "Ritz", "12"]]);

        Assert.That(text, Is.EqualTo(
            "H1   Hotel California  6" + Environment.NewLine +
            "H22  Ritz              12" + Environment.NewLine));
    }

    [Test]
    public void Of_NoRows_IsEmpty()
    {
        Assert.That(TextTable.Of([]), Is.Empty);
    }
}
