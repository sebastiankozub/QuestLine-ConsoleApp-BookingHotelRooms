using System.Reflection;

namespace Commandeer.App.Tests;

/// <summary>
/// <see cref="AppBuilder.Arguments{T}"/> (P2, design D50): the app's startup arguments bound to a record with
/// <see cref="ValueBinder"/>, and every problem with them in one <see cref="StartupException"/> with a usage line built
/// from the record.
/// </summary>
public sealed class StartupArgumentsTests
{
    /// <summary>The unit tests' record: two required arguments and an optional one.</summary>
    /// <param name="Hotels">The hotels file.</param>
    /// <param name="Bookings">The bookings file.</param>
    /// <param name="Nights">How many nights; 1 when not given.</param>
    private sealed record NightsArgs(string Hotels, string Bookings, int Nights = 1);

    /// <summary>A record whose parameter name has two words.</summary>
    /// <param name="BookingsFile">The bookings file.</param>
    private sealed record FileArgs(string BookingsFile);

    /// <summary>A record with a <see cref="bool"/>, which needs a value.</summary>
    /// <param name="Verbose">Whether to say more.</param>
    private sealed record FlagArgs(bool Verbose = false);

    /// <summary>A record with a parameter <see cref="ValueBinder"/> cannot bind.</summary>
    /// <param name="Ids">A list, which is not <see cref="IParsable{TSelf}"/>.</param>
    private sealed record ListArgs(List<int> Ids);

    /// <summary>A type with two public constructors, so it is not clear which one to bind.</summary>
    private sealed class TwoConstructors
    {
        /// <summary>The first constructor.</summary>
        public TwoConstructors()
        {
        }

        /// <summary>The second constructor.</summary>
        /// <param name="name">A name.</param>
        public TwoConstructors(string name) => _ = name;
    }

    /// <summary>A record that is abstract, so it cannot be created.</summary>
    /// <param name="Name">A name.</param>
    private abstract record AbstractArgs(string Name);

    /// <summary>A record whose constructor refuses every name, as a record checking its values might.</summary>
    /// <param name="Name">A name; always refused.</param>
    private sealed record ThrowingArgs(string Name)
    {
        /// <summary>The name; reading the parameter throws <see cref="ArgumentException"/>.</summary>
        public string Name { get; } = Name.Length >= 0 ? throw new ArgumentException("bad name") : Name;
    }

    /// <summary>The usage line's app name under the test runner.</summary>
    private static string App => Assembly.GetEntryAssembly()!.GetName().Name!;

    /// <summary>The usage line of <see cref="NightsArgs"/>.</summary>
    private static string NightsUsage => $"Usage: {App} --hotels <hotels> --bookings <bookings> [--nights <nights>]";

    [Test]
    public void Arguments_bind_to_the_record()
    {
        var app = AppBuilder.Create(["--hotels", "h.json", "--bookings", "b.json", "--nights", "3"]);

        Assert.That(app.Arguments<NightsArgs>(), Is.EqualTo(new NightsArgs("h.json", "b.json", 3)));
    }

    [Test]
    public void Optional_argument_takes_its_default()
    {
        var app = AppBuilder.Create(["--hotels", "h.json", "--bookings", "b.json"]);

        Assert.That(app.Arguments<NightsArgs>(), Is.EqualTo(new NightsArgs("h.json", "b.json", 1)));
    }

    /// <summary>A record whose optional parameters are an enum, a nullable number and a value type's default.</summary>
    /// <param name="Day">A day; Monday when not given.</param>
    /// <param name="Limit">A limit; none when not given.</param>
    /// <param name="Since">A time; the default one when not given.</param>
    private sealed record DefaultsArgs(DayOfWeek Day = DayOfWeek.Monday, int? Limit = null, DateTime Since = default);

    [Test]
    public void Optional_enum_nullable_and_default_struct_take_their_defaults()
    {
        var app = AppBuilder.Create([]);

        Assert.That(app.Arguments<DefaultsArgs>(), Is.EqualTo(new DefaultsArgs()));
    }

    [TestCase("--HOTELS", "--Bookings")]
    [TestCase("--hotels", "--bookings")]
    public void Names_match_ignoring_case(string hotels, string bookings)
    {
        var app = AppBuilder.Create([hotels, "h.json", bookings, "b.json"]);

        Assert.That(app.Arguments<NightsArgs>(), Is.EqualTo(new NightsArgs("h.json", "b.json")));
    }

    [TestCase("--bookingsFile")]
    [TestCase("--BOOKINGSFILE")]
    public void Names_match_ignoring_case_without_kebab_case(string name)
    {
        var app = AppBuilder.Create([name, "f.json"]);

        Assert.That(app.Arguments<FileArgs>(), Is.EqualTo(new FileArgs("f.json")));
    }

    [Test]
    public void Kebab_case_name_is_not_the_parameter()
    {
        var app = AppBuilder.Create(["--bookings-file", "f.json"]);

        Assert.That(() => app.Arguments<FileArgs>(),
            Throws.TypeOf<StartupException>().With.Property(nameof(StartupException.Problems)).EqualTo(new[]
            {
                "--bookingsFile is missing.",
                "--bookings-file is not an argument of this app.",
            }));
    }

    [Test]
    public void Missing_argument_fails_with_the_usage()
    {
        var app = AppBuilder.Create(["--bookings", "b.json"]);

        var exception = Assert.Throws<StartupException>(() => app.Arguments<NightsArgs>())!;

        Assert.Multiple(() =>
        {
            Assert.That(exception.Problems, Is.EqualTo(new[] { "--hotels is missing." }));
            Assert.That(exception.Usage, Is.EqualTo(NightsUsage));
            Assert.That(exception.Message, Is.EqualTo(string.Join(Environment.NewLine,
                "Startup arguments are not valid:",
                "  --hotels is missing.",
                NightsUsage)));
        });
    }

    [Test]
    public void Badly_typed_argument_fails()
    {
        var app = AppBuilder.Create(["--hotels", "h.json", "--bookings", "b.json", "--nights", "abc"]);

        var exception = Assert.Throws<StartupException>(() => app.Arguments<NightsArgs>())!;

        Assert.That(exception.Problems, Is.EqualTo(new[] { "'abc' is not a valid whole number for --nights." }));
    }

    [Test]
    public void Unknown_argument_fails()
    {
        var app = AppBuilder.Create(["--hotels", "h.json", "--bookings", "b.json", "--colour", "red"]);

        var exception = Assert.Throws<StartupException>(() => app.Arguments<NightsArgs>())!;

        Assert.That(exception.Problems, Is.EqualTo(new[] { "--colour is not an argument of this app." }));
    }

    [Test]
    public void Configuration_keys_environment_and_switches_are_not_unknown()
    {
        var app = AppBuilder.Create([
            "--hotels", "h.json", "--bookings", "b.json", "--UserInterface:Width", "80", "--environment", "Development",
            "-p", "Hotels()", "--script", "s.cmdr", "--output", "json", "--continue", "--pid", "12", "--timeout", "5",
        ]);

        Assert.That(app.Arguments<NightsArgs>(), Is.EqualTo(new NightsArgs("h.json", "b.json")));
    }

    [Test]
    public void Every_problem_in_one_message()
    {
        var app = AppBuilder.Create(["--nights", "abc", "--colour", "red"]);

        var exception = Assert.Throws<StartupException>(() => app.Arguments<NightsArgs>())!;

        Assert.That(exception.Message, Is.EqualTo(string.Join(Environment.NewLine,
            "Startup arguments are not valid:",
            "  --hotels is missing.",
            "  --bookings is missing.",
            "  'abc' is not a valid whole number for --nights.",
            "  --colour is not an argument of this app.",
            NightsUsage)));
    }

    [Test]
    public void Bool_needs_a_value()
    {
        var yes = AppBuilder.Create(["--verbose", "true"]);
        var no = AppBuilder.Create(["--verbose", "yes"]);

        var exception = Assert.Throws<StartupException>(() => no.Arguments<FlagArgs>())!;

        Assert.Multiple(() =>
        {
            Assert.That(yes.Arguments<FlagArgs>(), Is.EqualTo(new FlagArgs(true)));
            Assert.That(exception.Problems, Is.EqualTo(new[] { "'yes' is not a valid Boolean for --verbose." }));
            Assert.That(exception.Usage, Is.EqualTo($"Usage: {App} [--verbose <verbose>]"));
        });
    }

    [Test]
    public void Record_that_cannot_be_bound_is_a_declaration_error()
    {
        Assert.Multiple(() =>
        {
            Assert.That(() => AppBuilder.Create(["--ids", "1"]).Arguments<ListArgs>(),
                Throws.InvalidOperationException.With.Message.EqualTo(
                    "Startup arguments ListArgs: parameter 'Ids' has type List`1, which is not IParsable<T>."));
            Assert.That(() => AppBuilder.Create([]).Arguments<TwoConstructors>(),
                Throws.InvalidOperationException.With.Message.EqualTo(
                    "Startup arguments TwoConstructors: TwoConstructors needs exactly one public constructor."));
        });
    }

    [Test]
    public void Arguments_twice_is_refused()
    {
        var app = AppBuilder.Create(["--hotels", "h.json", "--bookings", "b.json"]);
        app.Arguments<NightsArgs>();

        Assert.Multiple(() =>
        {
            Assert.That(() => app.Arguments<NightsArgs>(), Throws.InvalidOperationException);
            Assert.That(() => app.Arguments<FlagArgs>(), Throws.InvalidOperationException);
        });
    }

    [Test]
    public void Abstract_record_is_a_declaration_error()
    {
        Assert.That(() => AppBuilder.Create(["--name", "a"]).Arguments<AbstractArgs>(),
            Throws.InvalidOperationException.With.Message.EqualTo(
                "Startup arguments AbstractArgs: AbstractArgs is abstract, so it cannot be created."));
    }

    [Test]
    public void Throwing_constructor_comes_out_unwrapped()
    {
        Assert.That(() => AppBuilder.Create(["--name", "a"]).Arguments<ThrowingArgs>(),
            Throws.ArgumentException.With.Message.EqualTo("bad name"));
    }

    [Test]
    public void Item_without_a_key_is_reported_as_written()
    {
        var app = AppBuilder.Create(["--hotels", "h.json", "--bookings", "b.json", "=x"]);

        var exception = Assert.Throws<StartupException>(() => app.Arguments<NightsArgs>())!;

        Assert.That(exception.Problems, Is.EqualTo(new[] { "=x is not an argument of this app." }));
    }
}
