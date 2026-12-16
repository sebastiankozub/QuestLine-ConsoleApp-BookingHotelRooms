using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// Settings of the CQRS pipeline, set with
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(
///     Microsoft.Extensions.DependencyInjection.IServiceCollection, Action{CqrsOptions},
///     System.Reflection.Assembly[])"/>.
/// One instance per service collection, read once by the dispatcher, which refuses a negative
/// <see cref="MaxNestingDepth"/>.
/// </summary>
public sealed class CqrsOptions
{
    /// <summary>The <see cref="MaxNestingDepth"/> when the app sets none.</summary>
    internal const int DefaultMaxNestingDepth = 16;

    /// <summary>
    /// How many requests deep a request sent from inside a handler may be nested below the top-level request; the
    /// next one is refused with an <see cref="Error.UnexpectedCode"/> failure that names the chain, so runaway
    /// recursion ends instead of exhausting the stack. 0 refuses every nested request; the default is 16.
    /// </summary>
    public int MaxNestingDepth { get; set; } = DefaultMaxNestingDepth;
}
