using System.Reflection;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Commandeer.App.Tests;

/// <summary>
/// Startup validation in <see cref="AppBuilder.BuildAsync"/> (P9, design D50): FluentValidation's
/// <see cref="IValidator{T}"/> for the record bound with <see cref="AppBuilder.Arguments{T}"/> and for each options
/// class bound with <see cref="AppBuilder.Options{T}"/> runs before the <see cref="AppBuilder.OnStart"/> actions, and
/// every failure comes in one <see cref="StartupException"/> with the usage line.
/// </summary>
public sealed class StartupValidationTests
{
    /// <summary>The tests' startup arguments.</summary>
    /// <param name="Orders">The orders file; must end with <c>.json</c>.</param>
    /// <param name="Days">How many days; must be greater than 0.</param>
    private sealed record OrdersArgs(string Orders, int Days = 7);

    /// <summary>The rules for <see cref="OrdersArgs"/>.</summary>
    private sealed class OrdersArgsValidator : AbstractValidator<OrdersArgs>
    {
        /// <summary>Sets the rules: the file ends with <c>.json</c> and the days are more than 0.</summary>
        public OrdersArgsValidator()
        {
            RuleFor(a => a.Orders).Must(o => o.EndsWith(".json", StringComparison.Ordinal));
            RuleFor(a => a.Days).GreaterThan(0);
        }
    }

    /// <summary>The tests' options, bound from the section <c>Orders</c>.</summary>
    private sealed class PageOptions
    {
        /// <summary>Orders per page; between 1 and 100.</summary>
        public int PageSize { get; set; } = 20;

        /// <summary>The page's title; not empty.</summary>
        public string Title { get; set; } = "Orders";
    }

    /// <summary>The rules for <see cref="PageOptions"/>.</summary>
    private sealed class PageOptionsValidator : AbstractValidator<PageOptions>
    {
        /// <summary>Sets the rules: a page size between 1 and 100 and a title.</summary>
        public PageOptionsValidator()
        {
            RuleFor(o => o.PageSize).InclusiveBetween(1, 100);
            RuleFor(o => o.Title).NotEmpty();
        }
    }

    /// <summary>A second options class, bound from the section <c>Limits</c>.</summary>
    private sealed class LimitOptions
    {
        /// <summary>The most orders to read; more than 0.</summary>
        public int Max { get; set; } = 10;
    }

    /// <summary>The rules for <see cref="LimitOptions"/>.</summary>
    private sealed class LimitOptionsValidator : AbstractValidator<LimitOptions>
    {
        /// <summary>Sets the rule: the most orders is more than 0.</summary>
        public LimitOptionsValidator() => RuleFor(o => o.Max).GreaterThan(0);
    }

    /// <summary>A record never bound with <see cref="AppBuilder.Arguments{T}"/>.</summary>
    /// <param name="Name">A name; empty by default.</param>
    private sealed record UnboundArgs(string Name = "");

    /// <summary>Refuses <see cref="UnboundArgs"/>' defaults.</summary>
    private sealed class UnboundArgsValidator : AbstractValidator<UnboundArgs>
    {
        /// <summary>Sets the rule: a name.</summary>
        public UnboundArgsValidator() => RuleFor(a => a.Name).NotEmpty();
    }

    /// <summary>An options class never bound with <see cref="AppBuilder.Options{T}"/>.</summary>
    private sealed class UnboundOptions
    {
        /// <summary>A name; empty by default.</summary>
        public string Name { get; set; } = "";
    }

    /// <summary>Refuses <see cref="UnboundOptions"/>' defaults.</summary>
    private sealed class UnboundOptionsValidator : AbstractValidator<UnboundOptions>
    {
        /// <summary>Sets the rule: a name.</summary>
        public UnboundOptionsValidator() => RuleFor(o => o.Name).NotEmpty();
    }

    /// <summary>A service a validator takes from the app's services.</summary>
    /// <param name="MaxDays">The most days allowed.</param>
    private sealed record DayLimit(int MaxDays);

    /// <summary>Refuses more days than <see cref="DayLimit"/> allows, with a message naming the limit.</summary>
    private sealed class DayLimitValidator : AbstractValidator<OrdersArgs>
    {
        /// <summary>Sets the rule from the limit the services give.</summary>
        /// <param name="limit">The limit.</param>
        public DayLimitValidator(DayLimit limit) =>
            RuleFor(a => a.Days).LessThanOrEqualTo(limit.MaxDays).WithMessage($"At most {limit.MaxDays} days.");
    }

    /// <summary>Refuses every title with an async rule.</summary>
    private sealed class AsyncTitleValidator : AbstractValidator<PageOptions>
    {
        /// <summary>Sets the async rule.</summary>
        public AsyncTitleValidator() =>
            RuleFor(o => o.Title)
                .MustAsync(async (_, _) =>
                {
                    await Task.Yield();
                    return false;
                })
                .WithMessage("The title is taken.");
    }

    /// <summary>A disposable service the app's provider owns.</summary>
    private sealed class Store : IDisposable
    {
        /// <summary>Whether the provider disposed it.</summary>
        public bool Disposed { get; private set; }

        /// <inheritdoc />
        public void Dispose() => Disposed = true;
    }

    /// <summary>Takes <see cref="Store"/> and throws from its rule, as a validator that reads a file might.</summary>
    private sealed class ThrowingValidator : AbstractValidator<PageOptions>
    {
        /// <summary>Sets the rule that throws.</summary>
        /// <param name="store">The store, resolved with the validator.</param>
        public ThrowingValidator(Store store)
        {
            _ = store;
            RuleFor(o => o.Title).Must(_ => throw new IOException("The disk is gone."));
        }
    }

    /// <summary>The usage line's app name under the test runner.</summary>
    private static string App => Assembly.GetEntryAssembly()!.GetName().Name!;

    /// <summary>The usage line of <see cref="OrdersArgs"/>.</summary>
    private static string OrdersUsage => $"Usage: {App} --orders <orders> [--days <days>]";

    private int _started;

    [SetUp]
    public void SetUp() => _started = 0;

    /// <summary>An app on <paramref name="args"/> with an <see cref="AppBuilder.OnStart"/> action that counts.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The builder.</returns>
    private AppBuilder Create(params string[] args)
    {
        var app = AppBuilder.Create(args);
        app.OnStart(_ =>
        {
            _started++;
            return Task.CompletedTask;
        });
        return app;
    }

    [Test]
    public async Task No_validator_means_no_check()
    {
        var app = Create("--orders", "o.json", "--days", "0", "--Orders:PageSize", "0");
        app.Arguments<OrdersArgs>();
        app.Options<PageOptions>("Orders");

        await using var services = await app.BuildAsync();

        Assert.That(_started, Is.EqualTo(1));
    }

    [Test]
    public async Task Valid_arguments_and_options_start()
    {
        var app = Create("--orders", "o.json", "--days", "3", "--Orders:PageSize", "50");
        app.Arguments<OrdersArgs>();
        app.Options<PageOptions>("Orders");
        app.Services.AddTransient<IValidator<OrdersArgs>, OrdersArgsValidator>();
        app.Services.AddTransient<IValidator<PageOptions>, PageOptionsValidator>();

        await using var services = await app.BuildAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_started, Is.EqualTo(1));
            Assert.That(services.GetRequiredService<IOptions<PageOptions>>().Value.PageSize, Is.EqualTo(50));
        });
    }

    [Test]
    public void Invalid_arguments_stop_startup_with_every_message()
    {
        var app = Create("--orders", "o.txt", "--days", "0");
        app.Arguments<OrdersArgs>();
        app.Services.AddTransient<IValidator<OrdersArgs>, OrdersArgsValidator>();

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        string[] problems =
        [
            "The specified condition was not met for 'Orders'.",
            "'Days' must be greater than '0'.",
        ];
        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems, Is.EqualTo(problems));
            Assert.That(failure.Usage, Is.EqualTo(OrdersUsage));
            Assert.That(failure.Message, Is.EqualTo(string.Join(Environment.NewLine,
                "Startup arguments are not valid:",
                "  " + problems[0],
                "  " + problems[1],
                OrdersUsage)));
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public void Invalid_options_are_prefixed_with_their_section()
    {
        var app = Create("--Orders:PageSize", "0", "--Orders:Title=");
        app.Options<PageOptions>("Orders");
        app.Services.AddTransient<IValidator<PageOptions>, PageOptionsValidator>();

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems, Is.EqualTo(new[]
            {
                "Orders: 'Page Size' must be between 1 and 100. You entered 0.",
                "Orders: 'Title' must not be empty.",
            }));
            Assert.That(failure.Usage, Is.EqualTo($"Usage: {App}"));
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public void Arguments_then_options_in_one_exception()
    {
        var app = Create("--orders", "o.json", "--days", "0", "--Orders:PageSize", "0", "--Limits:Max", "0");
        app.Arguments<OrdersArgs>();
        app.Options<PageOptions>("Orders");
        app.Options<LimitOptions>("Limits");
        app.Services.AddTransient<IValidator<LimitOptions>, LimitOptionsValidator>();
        app.Services.AddTransient<IValidator<PageOptions>, PageOptionsValidator>();
        app.Services.AddTransient<IValidator<OrdersArgs>, OrdersArgsValidator>();

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems, Is.EqualTo(new[]
            {
                "'Days' must be greater than '0'.",
                "Orders: 'Page Size' must be between 1 and 100. You entered 0.",
                "Limits: 'Max' must be greater than '0'.",
            }));
            Assert.That(failure.Usage, Is.EqualTo(OrdersUsage));
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public async Task Validator_of_a_type_not_bound_does_not_run()
    {
        var app = Create();
        app.Services.AddTransient<IValidator<UnboundArgs>, UnboundArgsValidator>();
        app.Services.AddTransient<IValidator<UnboundOptions>, UnboundOptionsValidator>();
        app.Services.Configure<UnboundOptions>(_ => { });

        await using var services = await app.BuildAsync();

        Assert.That(_started, Is.EqualTo(1));
    }

    [Test]
    public void Async_rule_and_validator_with_a_service_run()
    {
        var app = Create("--orders", "o.json", "--days", "9");
        app.Arguments<OrdersArgs>();
        app.Options<PageOptions>("Orders");
        app.Services.AddSingleton(new DayLimit(5));
        app.Services.AddTransient<IValidator<OrdersArgs>, DayLimitValidator>();
        app.Services.AddTransient<IValidator<PageOptions>, AsyncTitleValidator>();

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems, Is.EqualTo(new[] { "At most 5 days.", "Orders: The title is taken." }));
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public void Validator_that_throws_comes_out_unchanged()
    {
        var app = Create();
        app.Options<PageOptions>("Orders");
        app.Services.AddSingleton<Store>();
        Store? store = null;
        app.Services.AddTransient<IValidator<PageOptions>>(services =>
        {
            store = services.GetRequiredService<Store>();
            return new ThrowingValidator(store);
        });

        var failure = Assert.ThrowsAsync<IOException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Message, Is.EqualTo("The disk is gone."));
            Assert.That(store, Is.Not.Null, "the validator was resolved");
            Assert.That(store!.Disposed, Is.True);
            Assert.That(_started, Is.Zero);
        });
    }
}
