using Commandeer.Cmd.Attach;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// The C# name a startup message gives a mapped type (F20, F23): as the app writes it in <c>MapAttach&lt;T&gt;()</c>,
/// nested, generic, array and pointer types included, shared by <c>Commandeer.Cmd</c> and <c>Commandeer.Asp</c>.
/// </summary>
public sealed class CSharpNameTests
{
    [Test]
    public void Element_types_are_named_as_written()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CSharpName.Of(typeof(Outer.Inner[])), Is.EqualTo("Outer.Inner[]"));
            Assert.That(CSharpName.Of(typeof(Outer.Inner[,])), Is.EqualTo("Outer.Inner[,]"));
            Assert.That(CSharpName.Of(typeof(Outer.Inner[][])), Is.EqualTo("Outer.Inner[][]"));
            Assert.That(CSharpName.Of(typeof(Page<Outer.Inner[]>)), Is.EqualTo("Page<Outer.Inner[]>"));
            Assert.That(CSharpName.Of(typeof(Outer.Inner).MakePointerType()), Is.EqualTo("Outer.Inner*"));

            // F20's cases keep their names
            Assert.That(CSharpName.Of(typeof(Outer.Inner)), Is.EqualTo("Outer.Inner"));
            Assert.That(CSharpName.Of(typeof(Outer.Inner<Order>)), Is.EqualTo("Outer.Inner<Order>"));
            Assert.That(CSharpName.Of(typeof(Outer<Order>.Inner)), Is.EqualTo("Outer<Order>.Inner"));
            Assert.That(CSharpName.Of(typeof(Page<Outer.Inner>)), Is.EqualTo("Page<Outer.Inner>"));
            Assert.That(CSharpName.Of(typeof(CountQuery)), Is.EqualTo("CountQuery"));
        });
    }
}

// Types the startup messages name: at namespace level, so their C# names start at the outer type. Internal, so the
// scan of this assembly does not make them commands.

/// <summary>An outer type with nested types.</summary>
internal sealed class Outer
{
    /// <summary>A nested type.</summary>
    internal sealed class Inner;

    /// <summary>A nested generic type.</summary>
    /// <typeparam name="T">Any type.</typeparam>
    internal sealed class Inner<T>;

    /// <summary>A nested type that is not a request, so the scan never makes it a command.</summary>
    internal sealed class NotScanned;
}

/// <summary>A generic outer type with a nested type.</summary>
/// <typeparam name="T">Any type.</typeparam>
internal sealed class Outer<T>
{
    /// <summary>A nested type of a generic type.</summary>
    internal sealed class Inner;
}

/// <summary>A generic type.</summary>
/// <typeparam name="T">Any type.</typeparam>
internal sealed class Page<T>;

/// <summary>A type argument.</summary>
internal sealed record Order;
