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

    /// <summary>A scoped disposable service a scoped validator takes, as a <c>DbContext</c> would be.</summary>
    private sealed class ScopedStore : IDisposable
    {
        /// <summary>Whether its scope disposed it.</summary>
        public bool Disposed { get; private set; }

        /// <summary>Whether a validator used it.</summary>
        public bool Used { get; set; }

        /// <inheritdoc />
        public void Dispose() => Disposed = true;
    }

    /// <summary>A scoped validator that takes <see cref="ScopedStore"/>, marks it used and checks the title.</summary>
    private sealed class ScopedTitleValidator : AbstractValidator<PageOptions>
    {
        /// <summary>Sets the rule: a title, after marking the store used.</summary>
        /// <param name="store">The scoped store, resolved with the validator.</param>
        public ScopedTitleValidator(ScopedStore store) =>
            RuleFor(o => o.Title)
                .Must(title =>
                {
                    store.Used = true;
                    return !string.IsNullOrEmpty(title);
                })
                .WithMessage("'Title' must not be empty.");
    }

    /// <summary>The page settings nested in <see cref="PagedOptions"/>.</summary>
    private sealed class PagingOptions
    {
        /// <summary>Orders per page.</summary>
        public int Size { get; set; } = 20;
    }

    /// <summary>Options with a nested class, bound from the section <c>Orders</c>.</summary>
    private sealed class PagedOptions
    {
        /// <summary>The page settings, under <c>Orders:Paging</c>.</summary>
        public PagingOptions Paging { get; set; } = new();
    }

    /// <summary>Options that refer to their own type, bound from the section <c>Folders</c>.</summary>
    private sealed class FolderOptions
    {
        /// <summary>Files per folder.</summary>
        public int Size { get; set; }

        /// <summary>A sub-folder with the same settings, under <c>Folders:Sub</c>.</summary>
        public FolderOptions? Sub { get; set; }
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

    [Test]
    public void Scoped_validator_taking_a_scoped_service_runs_with_scope_validation_on()
    {
        var collection = new ServiceCollection();
        collection.AddScoped<ScopedStore>();
        collection.AddScoped<IValidator<PageOptions>, ScopedTitleValidator>();
        using var provider = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var options = new PageOptions { Title = "" };

        var failure = Assert.ThrowsAsync<StartupException>(() => StartupValidation.ThrowIfInvalidAsync(
            provider,
            [services => StartupValidation.MessagesAsync(services, options, "Orders")],
            $"Usage: {App}"));

        Assert.That(failure!.Problems, Is.EqualTo(new[] { "Orders: 'Title' must not be empty." }));
    }

    [Test]
    public async Task Validation_scope_is_disposed_before_OnStart()
    {
        var app = AppBuilder.Create([]);
        app.Options<PageOptions>("Orders");
        app.Services.AddScoped<ScopedStore>();
        ScopedStore? store = null;
        app.Services.AddScoped<IValidator<PageOptions>>(services =>
        {
            store = services.GetRequiredService<ScopedStore>();
            return new ScopedTitleValidator(store);
        });
        bool? disposedAtStart = null;
        app.OnStart(_ =>
        {
            disposedAtStart = store?.Disposed;
            return Task.CompletedTask;
        });

        await using var services = await app.BuildAsync();

        Assert.Multiple(() =>
        {
            Assert.That(store, Is.Not.Null, "the validator was resolved");
            Assert.That(store!.Used, Is.True, "the validator ran with the store");
            Assert.That(disposedAtStart, Is.True, "the validation scope ended before OnStart");
        });
    }

    [Test]
    public void Validation_scope_is_disposed_when_validation_fails()
    {
        var app = Create("--Orders:Title=");
        app.Options<PageOptions>("Orders");
        app.Services.AddScoped<ScopedStore>();
        ScopedStore? store = null;
        app.Services.AddScoped<IValidator<PageOptions>>(services =>
        {
            store = services.GetRequiredService<ScopedStore>();
            return new ScopedTitleValidator(store);
        });

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems, Is.EqualTo(new[] { "Orders: 'Title' must not be empty." }));
            Assert.That(store, Is.Not.Null, "the validator was resolved");
            Assert.That(store!.Disposed, Is.True, "the validation scope ended");
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public void Value_set_after_Options_is_the_one_validated()
    {
        var app = Create("--Orders:PageSize", "50");
        app.Options<PageOptions>("Orders");
        app.Configuration["Orders:PageSize"] = "0";
        app.Services.AddTransient<IValidator<PageOptions>, PageOptionsValidator>();

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems,
                Is.EqualTo(new[] { "Orders: 'Page Size' must be between 1 and 100. You entered 0." }));
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public void Options_configured_in_code_are_validated()
    {
        var app = Create("--Orders:PageSize", "50", "--Orders:Title", "Open orders");
        app.Options<PageOptions>("Orders").Configure(o => o.Title = "");
        app.Services.AddTransient<IValidator<PageOptions>, PageOptionsValidator>();

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems, Is.EqualTo(new[] { "Orders: 'Title' must not be empty." }));
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public void Unconvertible_option_stops_startup_without_a_validator()
    {
        var app = Create("--Orders:PageSize", "abc");
        app.Options<PageOptions>("Orders");

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems,
                Is.EqualTo(new[] { "Orders: 'abc' is not a valid whole number for PageSize." }));
            Assert.That(failure.Usage, Is.EqualTo($"Usage: {App}"));
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public void Unconvertible_option_is_listed_with_the_validators_messages()
    {
        var app = Create("--orders", "o.json", "--days", "0", "--Orders:PageSize", "abc", "--Limits:Max", "0");
        app.Arguments<OrdersArgs>();
        app.Options<PageOptions>("Orders");
        app.Options<LimitOptions>("Limits");
        app.Services.AddTransient<IValidator<OrdersArgs>, OrdersArgsValidator>();
        app.Services.AddTransient<IValidator<PageOptions>, PageOptionsValidator>();
        app.Services.AddTransient<IValidator<LimitOptions>, LimitOptionsValidator>();

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems, Is.EqualTo(new[]
            {
                "'Days' must be greater than '0'.",
                "Orders: 'abc' is not a valid whole number for PageSize.",
                "Limits: 'Max' must be greater than '0'.",
            }));
            Assert.That(failure.Usage, Is.EqualTo(OrdersUsage));
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public void Unconvertible_nested_option_names_its_path()
    {
        var app = Create("--Orders:Paging:Size", "x");
        app.Options<PagedOptions>("Orders");

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems,
                Is.EqualTo(new[] { "Orders: 'x' is not a valid whole number for Paging:Size." }));
            Assert.That(_started, Is.Zero);
        });
    }

    [Test]
    public void Unconvertible_option_in_a_self_referencing_class_is_listed()
    {
        var app = Create("--Folders:Sub:Size", "x");
        app.Options<FolderOptions>("Folders");

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildAsync());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems,
                Is.EqualTo(new[] { "Folders: 'x' is not a valid whole number for Sub:Size." }));
            Assert.That(_started, Is.Zero);
        });
    }
}
