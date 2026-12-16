using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// Registers the CQRS pipeline of <c>Commandeer.Cqrs.Abstractions</c> in an <see cref="IServiceCollection"/>, so
/// any host (the console app, ASP.NET, a test) can send requests through <see cref="IDispatcher"/>.
/// </summary>
public static class CqrsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the dispatcher, the built-in <see cref="ExceptionBehavior{TRequest, TResponse}"/>,
    /// <see cref="LoggingBehavior{TRequest, TResponse}"/>, <see cref="ValidationBehavior{TRequest, TResponse}"/> and
    /// <see cref="EventBehavior{TRequest, TResponse}"/>, the request-scoped <see cref="IEventCollector"/>, and every
    /// handler, event handler and FluentValidation validator found in <paramref name="assemblies"/>. A request may
    /// have one handler only; an event may have any number of handlers.
    /// </summary>
    /// <remarks>
    /// One singleton dispatcher is registered behind <see cref="ICommandDispatcher"/>,
    /// <see cref="IQueryDispatcher"/> and <see cref="IDispatcher"/>; each concrete, non-generic implementation of
    /// <see cref="IRequestHandler{TRequest, TResponse}"/>, <see cref="IEventHandler{TEvent}"/> or
    /// <see cref="FluentValidation.IValidator{T}"/> (usually an <see cref="FluentValidation.AbstractValidator{T}"/>) is
    /// registered as transient. Handlers registered before this call count against the one-handler rule; a handler,
    /// event handler or validator registered earlier with the same class is not added again, so a second call with
    /// the same assembly changes nothing. A validator the app registers by hand
    /// after this call is added beside the scanned one and reports its failures twice. An
    /// <see cref="IDispatcher"/> the app registered before this call is replaced: to wrap every request, register
    /// an <see cref="IPipelineBehavior{TRequest, TResponse}"/> with
    /// <see cref="AddCommandeerBehavior(IServiceCollection, Type)"/> instead. Behaviours are not scanned. The
    /// exception behaviour wraps every request at <see cref="BehaviorOrder.Exception"/>: a fault becomes an
    /// <see cref="Error.UnexpectedCode"/> failure with an id that is logged with the exception through the app's
    /// <c>ILoggerFactory</c>, if it registers one, and the caller's cancellation becomes an
    /// <see cref="Error.CancelledCode"/> failure. The logging behaviour runs inside it, at
    /// <see cref="BehaviorOrder.Logging"/>: with an <c>ILoggerFactory</c>, each request ends with one line naming the
    /// request, its outcome code and its duration, never its fields. The validation behaviour runs inside that, at
    /// <see cref="BehaviorOrder.Validation"/>: every validator of the request runs, and all their failures come back in
    /// one <see cref="Error.ValidationCode"/> failure before any behaviour with a higher order or the handler runs. The
    /// event behaviour runs inside that, at <see cref="BehaviorOrder.Event"/>: once a command's result leaving the
    /// app's behaviours is a success, the events its handler raised are published in raise order to their handlers,
    /// and a handler that throws is logged without changing the command's result; each call of the <c>next</c> an app
    /// behaviour receives is an attempt, and one that fails or throws drops its events even when the behaviour retries
    /// or swallows it. The collector is this call's to register: an <see cref="IEventCollector"/> the app registers
    /// itself, before or after this call, makes every request fail with <see cref="Error.UnexpectedCode"/>. A second
    /// call adds none of the built-ins again.
    /// </remarks>
    /// <param name="services">The collection to add to.</param>
    /// <param name="assemblies">Where to look for handlers, event handlers and validators; duplicates are
    /// ignored.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="InvalidOperationException">Two handlers answer the same request type, or the app registered
    /// <see cref="CqrsOptions"/> with a factory or a type instead of an instance.</exception>
    public static IServiceCollection AddCommandeerCqrs(this IServiceCollection services, params Assembly[] assemblies)
    {
        OptionsOf(services);
        services.AddSingleton<Dispatcher>();
        services.AddSingleton<IDispatcher>(provider => provider.GetRequiredService<Dispatcher>());
        services.AddSingleton<ICommandDispatcher>(provider => provider.GetRequiredService<Dispatcher>());
        services.AddSingleton<IQueryDispatcher>(provider => provider.GetRequiredService<Dispatcher>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(ExceptionBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(EventBehavior<,>)));
        services.TryAddScoped<EventCollector>();
        services.TryAddScoped<IEventCollector>(provider => provider.GetRequiredService<EventCollector>());

        var types = assemblies
            .Distinct()
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false });

        foreach (var type in types)
        {
            foreach (var contract in type.GetInterfaces().Where(i => i.IsGenericType))
            {
                var definition = contract.GetGenericTypeDefinition();

                if (definition == typeof(IRequestHandler<,>))
                {
                    var existing = services.FirstOrDefault(d => d.ServiceType == contract);
                    if (existing?.ImplementationType == type)
                        continue;
                    if (existing is not null)
                        throw new InvalidOperationException(
                            $"Two handlers for {contract.GetGenericArguments()[0].Name}: {existing.ImplementationType?.Name} and {type.Name}.");

                    services.AddTransient(contract, type);
                }
                else if (definition == typeof(FluentValidation.IValidator<>) || definition == typeof(IEventHandler<>))
                {
                    services.TryAddEnumerable(ServiceDescriptor.Transient(contract, type));
                }
            }
        }

        return services;
    }

    /// <summary>
    /// Registers the CQRS pipeline as <see cref="AddCommandeerCqrs(IServiceCollection, Assembly[])"/> does, and sets
    /// its <see cref="CqrsOptions"/>, such as <c>o =&gt; o.MaxNestingDepth = 8</c>.
    /// </summary>
    /// <remarks>
    /// The service collection holds one <see cref="CqrsOptions"/> instance: every call of either overload finds the
    /// same one, so a later call changes what an earlier one set, and a call without options keeps it. An instance the
    /// app registered before this call is the one set; one registered with a factory or a type is refused, since this
    /// call cannot set it. <paramref name="configure"/> runs on a copy, and the instance takes its values only once
    /// they are valid, so a call that throws leaves the options as they were.
    /// </remarks>
    /// <param name="services">The collection to add to.</param>
    /// <param name="configure">Sets the options; called once, on a copy, before anything else is registered.</param>
    /// <param name="assemblies">Where to look for handlers, event handlers and validators; duplicates are
    /// ignored.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="CqrsOptions.MaxNestingDepth"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">Two handlers answer the same request type, or the app registered
    /// <see cref="CqrsOptions"/> with a factory or a type instead of an instance.</exception>
    public static IServiceCollection AddCommandeerCqrs(
        this IServiceCollection services, Action<CqrsOptions> configure, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(configure);

        var options = OptionsOf(services);
        var copy = new CqrsOptions { MaxNestingDepth = options.MaxNestingDepth };
        configure(copy);
        if (copy.MaxNestingDepth < 0)
            throw new ArgumentOutOfRangeException(
                nameof(configure), copy.MaxNestingDepth, "CqrsOptions.MaxNestingDepth must be 0 or more.");

        options.MaxNestingDepth = copy.MaxNestingDepth;

        return services.AddCommandeerCqrs(assemblies);
    }

    /// <summary>The collection's one <see cref="CqrsOptions"/> instance, registered as a singleton on first use.</summary>
    /// <param name="services">The collection to look in.</param>
    /// <returns>The registered instance.</returns>
    /// <exception cref="InvalidOperationException">The app registered <see cref="CqrsOptions"/> with a factory or a
    /// type, so there is no instance to set.</exception>
    private static CqrsOptions OptionsOf(IServiceCollection services)
    {
        var registered = services.FirstOrDefault(d => d.ServiceType == typeof(CqrsOptions));
        if (registered?.ImplementationInstance is CqrsOptions options)
            return options;
        if (registered is not null)
            throw new InvalidOperationException(
                "CqrsOptions is registered by the app with a factory or a type, so AddCommandeerCqrs cannot set it; " +
                "register an instance, or set the options with AddCommandeerCqrs(o => ...).");

        options = new CqrsOptions();
        services.AddSingleton(options);
        return options;
    }

    /// <summary>
    /// Registers <typeparamref name="TBehavior"/> as a scoped <see cref="IPipelineBehavior{TRequest, TResponse}"/>
    /// for every request type it implements the interface for, so the dispatcher runs it around those handlers.
    /// Behaviours are never found by scanning; each one is registered with this method or
    /// <see cref="AddCommandeerBehavior(IServiceCollection, Type)"/>.
    /// </summary>
    /// <typeparam name="TBehavior">A class implementing one or more closed
    /// <see cref="IPipelineBehavior{TRequest, TResponse}"/>.</typeparam>
    /// <param name="services">The collection to add to.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="ArgumentException"><typeparamref name="TBehavior"/> is not a behaviour.</exception>
    public static IServiceCollection AddCommandeerBehavior<TBehavior>(this IServiceCollection services)
        where TBehavior : class => services.AddCommandeerBehavior(typeof(TBehavior));

    /// <summary>
    /// Registers <paramref name="behaviorType"/> as a scoped <see cref="IPipelineBehavior{TRequest, TResponse}"/>.
    /// A closed type wraps the requests it implements the interface for; an open generic with two type
    /// parameters, such as <c>typeof(AuditBehavior&lt;,&gt;)</c>, wraps every request its constraints allow.
    /// </summary>
    /// <remarks>
    /// Behaviours run in ascending <see cref="IPipelineBehavior{TRequest, TResponse}.Order"/>, and equal orders in
    /// registration order. Each request resolves a new instance in its own DI scope, so a behaviour can take the
    /// same scoped services as the handler.
    /// </remarks>
    /// <param name="services">The collection to add to.</param>
    /// <param name="behaviorType">The behaviour class, closed or an open generic.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="behaviorType"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="behaviorType"/> is not a concrete class implementing
    /// <see cref="IPipelineBehavior{TRequest, TResponse}"/>, or is an open generic that cannot be closed over
    /// <c>&lt;TRequest, TResponse&gt;</c>.</exception>
    public static IServiceCollection AddCommandeerBehavior(this IServiceCollection services, Type behaviorType)
    {
        ArgumentNullException.ThrowIfNull(behaviorType);

        var contracts = behaviorType is { IsClass: true, IsAbstract: false }
            ? behaviorType.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IPipelineBehavior<,>))
                .ToList()
            : [];

        if (behaviorType.IsGenericTypeDefinition)
        {
            var parameters = behaviorType.GetGenericArguments();
            if (parameters.Length != 2 || !contracts.Any(c => c.GetGenericArguments().SequenceEqual(parameters)))
                throw new ArgumentException(
                    $"{behaviorType.Name} must implement IPipelineBehavior<TRequest, TResponse> with its own two type parameters, in that order, to be registered as an open generic behaviour.",
                    nameof(behaviorType));

            services.AddScoped(typeof(IPipelineBehavior<,>), behaviorType);
            return services;
        }

        if (contracts.Count == 0 || behaviorType.ContainsGenericParameters)
            throw new ArgumentException(
                $"{behaviorType.Name} must be a class implementing IPipelineBehavior<TRequest, TResponse> to be registered as a behaviour.",
                nameof(behaviorType));

        foreach (var contract in contracts)
            services.AddScoped(contract, behaviorType);

        return services;
    }
}
